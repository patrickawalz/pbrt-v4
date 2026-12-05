// (not in pbrt-v4) texture_bercon_gradient.cs
//
// The shapes of the Gradient map of BerconMaps (which keeps the gradient of its own colour keys, where here it is the "band" texture):
// a number from 0 to 1 that is the place in a shape, ready to be the "amount" of a band, a ramp or a mix.
//
//     Texture "g" "float" "bercon_gradient" "string shape" "spiral"
//     Texture "c" "spectrum" "band" "texture amount" "g" "float offset0" 0 "rgb value0" [ 0 0 0 ] "float offset1" 1 "rgb value1" [ 1 .8 .2 ]
//     Texture "c" "spectrum" "bercon_gradient" "string shape" "radial" "float offset0" 0 "rgb value0" [ 0 0 0 ] "float offset1" 1 "rgb value1" [ 1 1 1 ]
//
// The shapes are of a point in the unit cube of texture space (scale the mapping to put the cube where it is wanted):
//
//     linear       x
//     radial       1 at the centre of the face (x, y) of the cube, 0 at the circle that touches its sides
//     rectangle    1 at the centre, 0 at the sides, as squares
//     diagonal     1 on the diagonal where x = y, going away from it to either side
//     pong         the angle from the y axis, folded at 45 degrees, from the origin
//     spiral       the angle from the centre around, 0 to 1 once round, and back
//     sweep        the angle from the y axis, from the origin, a quarter turn from 0 to 1
//     tartan       1 at the centre, 0 at the sides, as the crossing of two stripes (the shorter distance to the centre lines)
//     spherical    1 at the centre of the cube, 0 at the sphere that touches its sides
//     box          1 at the centre of the cube, 0 at the faces, as cubes
//
// The number is then ranged, "rangemin" to "rangemax" (0 to 1 by default), and looped: "stretch" holds the ends (the default), "tile"
// repeats, "mirror" repeats and turns every other, "none" is nothing outside (the float is "outside", 0; a spectrum gradient is its first stop).
// "reverse" gives 1 - the number. "texture distortion" is a float texture that moves it: the number is the number + (1 - 2 * distortion) times
// "distortionstrength" (0.05) before the range.
//
// What BerconMaps's gradient has that this has not: the places of the colours on the camera and the objects of Max (the distance to a
// node, the camera axes), its curve, and the interpolation of its keys other than linear and cubic (smooth, and the solid colours of each side);
// the band texture has the interpolations "none" (a step), "linear" and "cubic". And "source" "normal" is the normal of the shading point on an axis of
// the render space; Max's "view" is not given (no direction of the view is known to a texture).
//
//     source          uvw (the default, of the shapes above) or normal
//     normalaxis      x, y or z, for the normal: the component of it
//     normalfunction  perpendicular (the absolute value of the component, the default), towards (the component from -1 to 1 as 0 to 1)
//                     or fresnel (the Fresnel reflectance of the unpolarised light at the cosine that is the component, by "ior", 1.6)
//
//     GradientSettings              the shape, range, loop and distortion
//     FloatBerconGradientTexture    Texture "name" "float" "bercon_gradient"
//     SpectrumBerconGradientTexture Texture "name" "spectrum" "bercon_gradient"

using System;

namespace pbrt
{
    using static pbrt;

    // GradientSettings Definition
    public sealed unsafe class GradientSettings
    {
        // The shape of a place in the cube
        public enum Shape
        {
            Linear,
            Radial,
            Rectangle,
            Diagonal,
            Pong,
            Spiral,
            Sweep,
            Tartan,
            Spherical,
            Box
        }

        // What happens outside the range
        public enum Loop
        {
            Stretch,
            Tile,
            Mirror,
            None
        }

        // What the number is of
        public enum Source
        {
            Uvw,
            Normal
        }

        // What of the normal is the number
        public enum NormalFunction
        {
            Perpendicular,
            Towards,
            Fresnel
        }

        // GradientSettings Public Methods
        public GradientSettings(TextureMapping3D mapping, Shape shape, Source source, int normalAxis, NormalFunction normalFunction, float indexOfRefraction,
                                float rangeMinimum, float rangeMaximum, Loop loop, bool reverse, FloatTexture distortion, float distortionStrength)
        {
            this.mapping = mapping;
            this.shape = shape;
            this.source = source;
            this.normalAxis = normalAxis;
            this.normalFunction = normalFunction;
            this.indexOfRefraction = indexOfRefraction;
            this.rangeMinimum = rangeMinimum;
            this.rangeMaximum = rangeMaximum;
            this.loop = loop;
            this.reverse = reverse;
            this.distortion = distortion;
            this.distortionStrength = distortionStrength;
        }

        public Loop LoopMode
        {
            get
            {
                return loop;
            }
        }

        // The number 0 to 1 at a context; false is outside the range of a loop of "none"
        public bool Value(TextureEvalContext ctx, out float number)
        {
            return ValueAndDerivatives(ctx, default, out number, null, null);
        }

        // The number and, where a pointer is given, its derivative along each of the two directions of the surface: the gradient of the
        // shape in the mapped point, taken along the mapping's change of the point, then through the distortion, the range, the loop and
        // the reversal. The normal does not move with the point, so a number of the normal is flat. Outside a loop of "none", and held
        // at an end of "stretch", the number is flat.
        public bool ValueAndDerivatives(TextureEvalContext ctx, TextureDirections directions, out float number, Float* derivativeU, Float* derivativeV)
        {
            float d;
            float slopeU = 0f;
            float slopeV = 0f;
            if (source == Source.Uvw)
            {
                TexCoord3D c = mapping.Map(ctx);
                float x = (float)c.p.x;
                float y = (float)c.p.y;
                float z = (float)c.p.z;
                d = ShapeValue(shape, x, y, z);
                if (derivativeU != null || derivativeV != null)
                {
                    ShapeGradient(shape, x, y, z, out float gradientX, out float gradientY, out float gradientZ);
                    Vector3f dpdu = default;
                    Vector3f dpdv = default;
                    mapping.MapDerivatives(ctx, directions, derivativeU != null ? &dpdu : null, derivativeV != null ? &dpdv : null);
                    slopeU = gradientX * (float)dpdu.x + gradientY * (float)dpdu.y + gradientZ * (float)dpdu.z;
                    slopeV = gradientX * (float)dpdv.x + gradientY * (float)dpdv.y + gradientZ * (float)dpdv.z;
                }
            }
            else
            {
                d = NormalValue(ctx);
            }

            if (distortion != null)
            {
                Float distortionU = 0;
                Float distortionV = 0;
                Float moved = distortion.Evaluate(ctx, directions, derivativeU != null ? &distortionU : null, derivativeV != null ? &distortionV : null);
                d += (1f - (float)moved * 2f) * distortionStrength;
                slopeU -= 2f * distortionStrength * (float)distortionU;
                slopeV -= 2f * distortionStrength * (float)distortionV;
            }

            float scale = 1f / (rangeMaximum - rangeMinimum);
            d = (d - rangeMinimum) * scale;
            number = 0f;
            switch (loop)
            {
                case Loop.Stretch:
                    if (d <= 0f || d >= 1f)
                    {
                        scale = 0f;
                    }
                    d = Math.Clamp(d, 0f, 1f);
                    break;
                case Loop.Tile:
                    d = d - (float)(int)d;
                    if (d < 0f)
                    {
                        d = 1f + d;
                    }
                    break;
                case Loop.Mirror:
                    {
                        if (d < 0f)
                        {
                            d = -d;
                            scale = -scale;
                        }
                        int whole = (int)d;
                        if (whole % 2 == 0)
                        {
                            d = d - whole;
                        }
                        else
                        {
                            d = 1f - d + whole;
                            scale = -scale;
                        }
                        break;
                    }
                default:
                    if (d < 0f || d > 1f)
                    {
                        if (derivativeU != null)
                        {
                            *derivativeU = 0;
                        }
                        if (derivativeV != null)
                        {
                            *derivativeV = 0;
                        }
                        return false;
                    }
                    break;
            }

            if (reverse)
            {
                scale = -scale;
            }
            if (derivativeU != null)
            {
                *derivativeU = slopeU * scale;
            }
            if (derivativeV != null)
            {
                *derivativeV = slopeV * scale;
            }
            number = reverse ? 1f - d : d;
            return true;
        }

        // The gradient of the number of a shape in the point of the unit cube, in closed form (where the number has a kink, the side of it
        // that ShapeValue() takes; at the centre, where it has none to give, zero)
        public static void ShapeGradient(Shape shape, float x, float y, float z, out float gradientX, out float gradientY, out float gradientZ)
        {
            gradientX = 0f;
            gradientY = 0f;
            gradientZ = 0f;
            switch (shape)
            {
                case Shape.Linear:
                    gradientX = 1f;
                    break;
                case Shape.Radial:
                    {
                        x -= 0.5f;
                        y -= 0.5f;
                        float length = MathF.Sqrt(x * x + y * y);
                        if (length > 0f)
                        {
                            gradientX = -2f * x / length;
                            gradientY = -2f * y / length;
                        }
                        break;
                    }
                case Shape.Rectangle:
                    {
                        x -= 0.5f;
                        y -= 0.5f;
                        if (MathF.Abs(x) > MathF.Abs(y))
                        {
                            gradientX = -2f * MathF.Sign(x);
                        }
                        else
                        {
                            gradientY = -2f * MathF.Sign(y);
                        }
                        break;
                    }
                case Shape.Diagonal:
                    {
                        float side = MathF.Sign(x - y);
                        gradientX = -side;
                        gradientY = side;
                        break;
                    }
                case Shape.Pong:
                    {
                        float lengthSquared = x * x + y * y;
                        if (lengthSquared == 0f)
                        {
                            break;
                        }
                        // The angle from the y axis, acos(y / length), has the gradient (y sign(x), -|x|) / length^2
                        float angle = MathF.Acos(y / MathF.Sqrt(lengthSquared));
                        float scale = 4f / MathF.PI;
                        if (angle > MathF.PI / 4f)
                        {
                            scale = -scale;
                        }
                        gradientX = y * MathF.Sign(x) / lengthSquared * scale;
                        gradientY = -MathF.Abs(x) / lengthSquared * scale;
                        break;
                    }
                case Shape.Spiral:
                    {
                        x -= 0.5f;
                        y -= 0.5f;
                        float lengthSquared = x * x + y * y;
                        if (lengthSquared == 0f)
                        {
                            break;
                        }
                        // The turn of a whole circle, whichever half of it the point is in
                        float scale = 1f / (2f * MathF.PI * lengthSquared);
                        gradientX = y * scale;
                        gradientY = -x * scale;
                        break;
                    }
                case Shape.Sweep:
                    {
                        float lengthSquared = x * x + y * y;
                        if (lengthSquared == 0f)
                        {
                            break;
                        }
                        float scale = 2f / MathF.PI;
                        gradientX = y * MathF.Sign(x) / lengthSquared * scale;
                        gradientY = -MathF.Abs(x) / lengthSquared * scale;
                        break;
                    }
                case Shape.Tartan:
                    {
                        x -= 0.5f;
                        y -= 0.5f;
                        if (MathF.Abs(x) < MathF.Abs(y))
                        {
                            gradientX = -2f * MathF.Sign(x);
                        }
                        else
                        {
                            gradientY = -2f * MathF.Sign(y);
                        }
                        break;
                    }
                case Shape.Spherical:
                    {
                        x -= 0.5f;
                        y -= 0.5f;
                        z -= 0.5f;
                        float length = MathF.Sqrt(x * x + y * y + z * z);
                        if (length > 0f)
                        {
                            gradientX = -2f * x / length;
                            gradientY = -2f * y / length;
                            gradientZ = -2f * z / length;
                        }
                        break;
                    }
                default:
                    {
                        x -= 0.5f;
                        y -= 0.5f;
                        z -= 0.5f;
                        float absoluteX = MathF.Abs(x);
                        float absoluteY = MathF.Abs(y);
                        float absoluteZ = MathF.Abs(z);
                        if (absoluteX >= absoluteY && absoluteX >= absoluteZ)
                        {
                            gradientX = -2f * MathF.Sign(x);
                        }
                        else if (absoluteY >= absoluteZ)
                        {
                            gradientY = -2f * MathF.Sign(y);
                        }
                        else
                        {
                            gradientZ = -2f * MathF.Sign(z);
                        }
                        break;
                    }
            }
        }

        // The number of a shape at a point of the unit cube
        public static float ShapeValue(Shape shape, float x, float y, float z)
        {
            switch (shape)
            {
                case Shape.Linear:
                    return x;
                case Shape.Radial:
                    x -= 0.5f;
                    y -= 0.5f;
                    return 1f - MathF.Sqrt(x * x + y * y) * 2f;
                case Shape.Rectangle:
                    x = MathF.Abs(x - 0.5f);
                    y = MathF.Abs(y - 0.5f);
                    return 1f - (x > y ? x : y) * 2f;
                case Shape.Diagonal:
                    return 1f - MathF.Abs(x - y);
                case Shape.Pong:
                    {
                        float length = MathF.Sqrt(x * x + y * y);
                        if (length == 0f)
                        {
                            return 0f;
                        }
                        float angle = MathF.Acos(y / length);
                        if (angle > MathF.PI / 4f)
                        {
                            angle = MathF.PI / 2f - angle;
                        }
                        return angle / MathF.PI * 4f;
                    }
                case Shape.Spiral:
                    {
                        x -= 0.5f;
                        y -= 0.5f;
                        float length = MathF.Sqrt(x * x + y * y);
                        if (length == 0f)
                        {
                            return 0f;
                        }
                        float angle = MathF.Acos(y / length) / MathF.PI / 2f;
                        return x / length > 0f ? angle : 1f - angle;
                    }
                case Shape.Sweep:
                    {
                        float length = MathF.Sqrt(x * x + y * y);
                        if (length == 0f)
                        {
                            return 0f;
                        }
                        return MathF.Acos(y / length) / MathF.PI * 2f;
                    }
                case Shape.Tartan:
                    x = MathF.Abs(x - 0.5f);
                    y = MathF.Abs(y - 0.5f);
                    return 1f - (x < y ? x : y) * 2f;
                case Shape.Spherical:
                    x -= 0.5f;
                    y -= 0.5f;
                    z -= 0.5f;
                    return 1f - MathF.Sqrt(x * x + y * y + z * z) * 2f;
                default:
                    {
                        x = MathF.Abs(x - 0.5f);
                        y = MathF.Abs(y - 0.5f);
                        z = MathF.Abs(z - 0.5f);
                        float largest = Math.Max(x, Math.Max(y, z));
                        return 1f - largest * 2f;
                    }
            }
        }

        public override string ToString()
        {
            return StringPrintf("[ GradientSettings shape: %d range: %f %f ]", (int)shape, rangeMinimum, rangeMaximum);
        }

        public static GradientSettings Read(TextureParameterDictionary parameters, Transform renderFromTexture, FileLoc loc, Allocator alloc)
        {
            Shape shape = Shape.Linear;
            string shapeName = parameters.GetOneString("shape", "linear");
            switch (shapeName)
            {
                case "linear":
                    shape = Shape.Linear;
                    break;
                case "radial":
                    shape = Shape.Radial;
                    break;
                case "rectangle":
                    shape = Shape.Rectangle;
                    break;
                case "diagonal":
                    shape = Shape.Diagonal;
                    break;
                case "pong":
                    shape = Shape.Pong;
                    break;
                case "spiral":
                    shape = Shape.Spiral;
                    break;
                case "sweep":
                    shape = Shape.Sweep;
                    break;
                case "tartan":
                    shape = Shape.Tartan;
                    break;
                case "spherical":
                    shape = Shape.Spherical;
                    break;
                case "box":
                    shape = Shape.Box;
                    break;
                default:
                    ErrorExit(loc, StringPrintf("bercon_gradient: unknown \"shape\" \"%s\"; it is linear, radial, rectangle, diagonal, pong, spiral, sweep, tartan, spherical or box.", shapeName));
                    break;
            }

            Source source = Source.Uvw;
            string sourceName = parameters.GetOneString("source", "uvw");
            if (sourceName == "normal")
            {
                source = Source.Normal;
            }
            else if (sourceName != "uvw")
            {
                ErrorExit(loc, StringPrintf("bercon_gradient: unknown \"source\" \"%s\"; it is uvw or normal.", sourceName));
            }

            int axis = 0;
            string axisName = parameters.GetOneString("normalaxis", "z");
            if (axisName == "x")
            {
                axis = 0;
            }
            else if (axisName == "y")
            {
                axis = 1;
            }
            else if (axisName == "z")
            {
                axis = 2;
            }
            else
            {
                ErrorExit(loc, StringPrintf("bercon_gradient: unknown \"normalaxis\" \"%s\"; it is x, y or z.", axisName));
            }

            NormalFunction function = NormalFunction.Perpendicular;
            string functionName = parameters.GetOneString("normalfunction", "perpendicular");
            if (functionName == "perpendicular")
            {
                function = NormalFunction.Perpendicular;
            }
            else if (functionName == "towards")
            {
                function = NormalFunction.Towards;
            }
            else if (functionName == "fresnel")
            {
                function = NormalFunction.Fresnel;
            }
            else
            {
                ErrorExit(loc, StringPrintf("bercon_gradient: unknown \"normalfunction\" \"%s\"; it is perpendicular, towards or fresnel.", functionName));
            }

            Loop loop = Loop.Stretch;
            string loopName = parameters.GetOneString("loop", "stretch");
            if (loopName == "stretch")
            {
                loop = Loop.Stretch;
            }
            else if (loopName == "tile")
            {
                loop = Loop.Tile;
            }
            else if (loopName == "mirror")
            {
                loop = Loop.Mirror;
            }
            else if (loopName == "none")
            {
                loop = Loop.None;
            }
            else
            {
                ErrorExit(loc, StringPrintf("bercon_gradient: unknown \"loop\" \"%s\"; it is stretch, tile, mirror or none.", loopName));
            }

            float rangeMinimum = (float)parameters.GetOneFloat("rangemin", 0f);
            float rangeMaximum = (float)parameters.GetOneFloat("rangemax", 1f);
            if (rangeMinimum > rangeMaximum)
            {
                float swap = rangeMinimum;
                rangeMinimum = rangeMaximum;
                rangeMaximum = swap;
            }
            if (rangeMinimum == rangeMaximum)
            {
                ErrorExit(loc, "bercon_gradient: \"rangemin\" and \"rangemax\" must differ.");
            }

            return new GradientSettings(TextureMapping3D.Create(parameters, renderFromTexture, loc, alloc), shape, source, axis, function,
                                        (float)parameters.GetOneFloat("ior", 1.6f), rangeMinimum, rangeMaximum, loop, parameters.GetOneBool("reverse", false),
                                        parameters.GetFloatTextureOrNull("distortion", alloc), (float)parameters.GetOneFloat("distortionstrength", 0.05f));
        }

        // The number of the normal
        private float NormalValue(TextureEvalContext ctx)
        {
            float component = normalAxis == 0 ? (float)ctx.n.x : normalAxis == 1 ? (float)ctx.n.y : (float)ctx.n.z;
            switch (normalFunction)
            {
                case NormalFunction.Perpendicular:
                    return MathF.Abs(component);
                case NormalFunction.Towards:
                    return (component + 1f) / 2f;
                default:
                    {
                        // Fresnel reflectance of unpolarised light, from air to a medium of this index, at the cosine
                        float cosineIncident = MathF.Abs(component);
                        float sineTransmitted = (1f / indexOfRefraction) * MathF.Sqrt(Math.Max(0f, 1f - cosineIncident * cosineIncident));
                        float cosineTransmitted = MathF.Sqrt(Math.Max(0f, 1f - sineTransmitted * sineTransmitted));
                        float perpendicular = (indexOfRefraction * cosineTransmitted - cosineIncident) / (indexOfRefraction * cosineTransmitted + cosineIncident);
                        float parallel = (cosineTransmitted - indexOfRefraction * cosineIncident) / (cosineTransmitted + indexOfRefraction * cosineIncident);
                        return 1f - 0.5f * (perpendicular * perpendicular + parallel * parallel);
                    }
            }
        }

        private TextureMapping3D mapping;
        private Shape shape;
        private Source source;
        private int normalAxis;
        private NormalFunction normalFunction;
        private float indexOfRefraction;
        private float rangeMinimum, rangeMaximum;
        private Loop loop;
        private bool reverse;
        private FloatTexture distortion;
        private float distortionStrength;
    }

    // FloatBerconGradientTexture Definition
    public sealed unsafe class FloatBerconGradientTexture : FloatTexture
    {
        public override bool HasAnalyticDerivatives()
        {
            return true;
        }

        protected override Float ValueAndDerivatives(TextureEvalContext ctx, TextureDirections directions, Float* dfdu, Float* dfdv)
        {
            if (settings.ValueAndDerivatives(ctx, directions, out float number, dfdu, dfdv))
            {
                return number;
            }
            return outside;
        }

        // FloatBerconGradientTexture Public Methods
        public FloatBerconGradientTexture(GradientSettings settings, Float outside)
        {
            this.settings = settings;
            this.outside = outside;
        }

        public override Float MinValue()
        {
            return std.min((Float)0, outside);
        }

        public override Float MaxValue()
        {
            return std.max((Float)1, outside);
        }

        public override void RegionBounds(Bounds3f region, out Float lo, out Float hi)
        {
            lo = MinValue();
            hi = MaxValue();
        }

        public override Float Evaluate(TextureEvalContext ctx)
        {
            return settings.Value(ctx, out float number) ? number : outside;
        }

        public override string ToString()
        {
            return StringPrintf("[ FloatBerconGradientTexture settings: %s ]", settings);
        }

        public static FloatBerconGradientTexture Create(Transform renderFromTexture, TextureParameterDictionary parameters, FileLoc loc, Allocator alloc)
        {
            return new FloatBerconGradientTexture(GradientSettings.Read(parameters, renderFromTexture, loc, alloc), parameters.GetOneFloat("outside", 0f));
        }

        private GradientSettings settings;
        private Float outside;
    }

    // BerconGradientAmount Definition: the number of a gradient, as the amount of a band
    public sealed unsafe class BerconGradientAmount : FloatTexture
    {
        public override bool HasAnalyticDerivatives()
        {
            return true;
        }

        protected override Float ValueAndDerivatives(TextureEvalContext ctx, TextureDirections directions, Float* dfdu, Float* dfdv)
        {
            if (settings.ValueAndDerivatives(ctx, directions, out float number, dfdu, dfdv))
            {
                return number;
            }
            return 0;
        }

        // BerconGradientAmount Public Methods
        public BerconGradientAmount(GradientSettings settings)
        {
            this.settings = settings;
        }

        public override Float MinValue()
        {
            return 0;
        }

        public override Float MaxValue()
        {
            return 1;
        }

        public override void RegionBounds(Bounds3f region, out Float lo, out Float hi)
        {
            lo = 0;
            hi = 1;
        }

        public override Float Evaluate(TextureEvalContext ctx)
        {
            return settings.Value(ctx, out float number) ? number : 0;
        }

        public override string ToString()
        {
            return StringPrintf("[ BerconGradientAmount settings: %s ]", settings);
        }

        private GradientSettings settings;
    }

    // SpectrumBerconGradientTexture Definition
    public static class SpectrumBerconGradientTexture
    {
        // The gradient of the colour stops of the parameters ("offsetN" and "valueN", and "interpolation", as the band has them): a band of the number
        public static SpectrumBandTexture Create(Transform renderFromTexture, TextureParameterDictionary parameters, SpectrumType spectrumType,
                                                 FileLoc loc, Allocator alloc)
        {
            GradientSettings settings = GradientSettings.Read(parameters, renderFromTexture, loc, alloc);
            BandTable table = BandTable.Read(parameters, "bercon_gradient", loc, out RGB[] values);
            return new SpectrumBandTexture(new BerconGradientAmount(settings), table, values, spectrumType);
        }
    }
}
