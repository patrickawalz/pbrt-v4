// (not in pbrt-v4) sdfextras.cs
//
// More operators and fields for Shape "sdf":
//
//   screw(a, count, degrees, rise)               count copies of the shape, the copy k turned about the y axis by k degrees and lifted by k rise
//   taper(a, k)                                  the shape narrowed along y: its x and z are multiplied by 1 + k y
//   tpms("p"|"d"|"neovius"|"iwp", period, thickness)   triply periodic minimal surfaces (the gyroid is gyroid(...))
//   mandelbox(scale, iterations, extent [, minRadius, fixedRadius, foldingLimit, safety])   the box and ball folds of the Mandelbox
//   apollonian(iterations, inversionScale, thickness [, safety])  sierpinski(iterations [, scale])             the solid Sierpinski tetrahedron in [-1, 1]^3 (scale 2 for the gasket)
//   stairsunion(a, b, r, n)  stairsintersect  stairssubtract  columnsunion(a, b, r, n)  columnsintersect  columnssubtract
//                                                the stepped and the columned blends of hg_sdf (Mercury): n steps (columns) over the width r
//   lissajous(ax, ay, az, fx, fy, fz, phase, tube)   a tube about the closed curve (ax sin(fx t + phase), ay sin(fy t), az sin(fz t))

using System;
using System.Linq.Expressions;

namespace pbrt
{

    // SdfScrew Definition: the copies of a child along a screw, k turned by k * degrees about the y axis and lifted by k * rise
    public sealed class SdfScrew : SdfNode
    {
        // The native (u, v) of the child in the frame of the copy that the point is nearest to
        public override bool NativeUv(SdfVector p, out double u, out double v)
        {
            int nearest = 0;
            double least = double.PositiveInfinity;
            for (int k = 0; k < count; ++k)
            {
                double value = fast.Evaluate(Read(k, p));
                if (value < least)
                {
                    least = value;
                    nearest = k;
                }
            }
            return child.NativeUv(Read(nearest, p), out u, out v);
        }

        private const int MaximumCopies = 512;

        public SdfScrew(SdfNode child, int count, double degrees, double rise)
        {
            if (count < 1 || count > MaximumCopies)
            {
                throw new ArgumentException("the number of copies is from 1 to " + MaximumCopies);
            }
            this.child = child;
            this.count = count;
            this.rise = rise;
            fast = SdfCompiledNode.Compile(child);
            cosines = new double[count];
            sines = new double[count];
            for (int k = 0; k < count; ++k)
            {
                double angle = degrees * k * Math.PI / 180;
                cosines[k] = Math.Cos(angle);
                sines[k] = Math.Sin(angle);
            }
            prunable = SdfWarpMath.BallOf(child, out SdfVector ballCenter, out ballRadius);
            centers = new SdfVector[count];
            for (int k = 0; k < count; ++k)
            {
                // The copy k is the child turned by the angle (x' = c x + s z, z' = c z - s x) and lifted
                centers[k] = new SdfVector(cosines[k] * ballCenter.x + sines[k] * ballCenter.z, ballCenter.y + k * rise, cosines[k] * ballCenter.z - sines[k] * ballCenter.x);
            }
        }

        private SdfVector Read(int k, SdfVector p)
        {
            // The point in the frame of the copy: lowered, then turned back
            double y = p.y - k * rise;
            return new SdfVector(cosines[k] * p.x - sines[k] * p.z, y, sines[k] * p.x + cosines[k] * p.z);
        }

        public override double Evaluate(SdfVector p)
        {
            if (!prunable)
            {
                double least = double.PositiveInfinity;
                for (int k = 0; k < count; ++k)
                {
                    least = Math.Min(least, fast.Evaluate(Read(k, p)));
                }
                return least;
            }
            Span<double> gaps = stackalloc double[count];
            int nearest = 0;
            for (int k = 0; k < count; ++k)
            {
                gaps[k] = (p - centers[k]).Length() - ballRadius;
                if (gaps[k] < gaps[nearest])
                {
                    nearest = k;
                }
            }
            double best = fast.Evaluate(Read(nearest, p));
            for (int k = 0; k < count; ++k)
            {
                if (k != nearest && gaps[k] < best)
                {
                    best = Math.Min(best, fast.Evaluate(Read(k, p)));
                }
            }
            return best;
        }

        public override double Lipschitz()
        {
            return child.Lipschitz();
        }

        public override bool IsRigorous()
        {
            return child.IsRigorous();
        }

        public override int NodeCount()
        {
            return 1 + child.NodeCount();
        }

        public override void Weights(SdfVector p, SdfWeights w, double weight)
        {
            int nearest = 0;
            double best = double.PositiveInfinity;
            for (int k = 0; k < count; ++k)
            {
                double value = child.Evaluate(Read(k, p));
                if (value < best)
                {
                    best = value;
                    nearest = k;
                }
            }
            child.Weights(Read(nearest, p), w, weight);
        }

        public override bool Bounds(out SdfVector lower, out SdfVector upper, out bool grows)
        {
            if (!child.Bounds(out lower, out upper, out grows))
            {
                return SdfExtent.None(out lower, out upper, out grows);
            }
            double reach = Math.Sqrt(Math.Max(lower.x * lower.x, upper.x * upper.x) + Math.Max(lower.z * lower.z, upper.z * upper.z));
            double lift = (count - 1) * rise;
            lower = new SdfVector(-reach, lower.y + Math.Min(0, lift), -reach);
            upper = new SdfVector(reach, upper.y + Math.Max(0, lift), reach);
            return true;
        }

        private readonly SdfNode child, fast;
        private readonly int count;
        private readonly double rise, ballRadius;
        private readonly bool prunable;
        private readonly double[] cosines, sines;
        private readonly SdfVector[] centers;
    }

    // SdfTaper Definition: x and z of the shape are multiplied by s(y) = 1 + k y, so the field reads the child at (x / s, y, z / s)
    public sealed class SdfTaper : SdfNode
    {
        public override bool NativeUv(SdfVector p, out double u, out double v)
        {
            double s = Math.Max(1 + k * p.y, floor);
            return child.NativeUv(new SdfVector(p.x / s, p.y, p.z / s), out u, out v);
        }

        public SdfTaper(SdfNode child, double k, double domainRadius)
        {
            if (Math.Abs(k) * domainRadius >= 1)
            {
                throw new ArgumentException("the taper would reach zero width inside the domain (k times the domain radius must be below 1)");
            }
            this.child = child;
            this.k = k;
            double smallest = 1 - Math.Abs(k) * domainRadius;
            floor = smallest;
            // The derivative of the read point: 1 / s along x and z, and -k x / s^2 (and -k z / s^2) with y
            double side = Math.Abs(k) * domainRadius / (smallest * smallest);
            double[] bound = { 1 / smallest, side, 0, 0, 1, 0, 0, side, 1 / smallest };
            lipschitz = child.Lipschitz() * SdfWarpMath.StretchBound(bound);
        }

        public override double Evaluate(SdfVector p)
        {
            double s = Math.Max(1 + k * p.y, floor);
            return child.Evaluate(new SdfVector(p.x / s, p.y, p.z / s));
        }

        public override Expression Compile(SdfCompileContext context, Expression x, Expression y, Expression z)
        {
            Expression s = context.Define(context.Max(context.Add(context.Constant(1), context.Multiply(context.Constant(k), y)), context.Constant(floor)));
            return context.Compile(child, context.Define(context.Divide(x, s)), y, context.Define(context.Divide(z, s)));
        }

        public override double Lipschitz()
        {
            return lipschitz;
        }

        public override bool IsRigorous()
        {
            return child.IsRigorous();
        }

        public override int NodeCount()
        {
            return 1 + child.NodeCount();
        }

        public override void Weights(SdfVector p, SdfWeights w, double weight)
        {
            double s = Math.Max(1 + k * p.y, floor);
            child.Weights(new SdfVector(p.x / s, p.y, p.z / s), w, weight);
        }

        public override bool Bounds(out SdfVector lower, out SdfVector upper, out bool grows)
        {
            if (!child.Bounds(out lower, out upper, out grows))
            {
                return SdfExtent.None(out lower, out upper, out grows);
            }
            double atLower = Math.Max(1 + k * lower.y, floor), atUpper = Math.Max(1 + k * upper.y, floor);
            double minX = Math.Min(Math.Min(lower.x * atLower, lower.x * atUpper), Math.Min(upper.x * atLower, upper.x * atUpper));
            double maxX = Math.Max(Math.Max(lower.x * atLower, lower.x * atUpper), Math.Max(upper.x * atLower, upper.x * atUpper));
            double minZ = Math.Min(Math.Min(lower.z * atLower, lower.z * atUpper), Math.Min(upper.z * atLower, upper.z * atUpper));
            double maxZ = Math.Max(Math.Max(lower.z * atLower, lower.z * atUpper), Math.Max(upper.z * atLower, upper.z * atUpper));
            lower = new SdfVector(minX, lower.y, minZ);
            upper = new SdfVector(maxX, upper.y, maxZ);
            grows = false;
            return true;
        }

        private readonly SdfNode child;
        private readonly double k, lipschitz, floor;
    }

    // SdfTpms Definition: the sheet |f| = t of a triply periodic minimal surface, with the gradient of f bounded in closed form
    public sealed class SdfTpms : SdfNode
    {
        public SdfTpms(string kind, double period, double thickness)
        {
            if (!(period > 0))
            {
                throw new ArgumentException("the period must be above 0");
            }
            switch (kind)
            {
                case "p":
                    this.kind = 0;
                    // |grad f|^2 = sin^2 x + sin^2 y + sin^2 z
                    gradientBound = Math.Sqrt(3);
                    break;
                case "d":
                    this.kind = 1;
                    // Each partial derivative is cos x cos(y - z) - sin x sin(y + z), at most sqrt(2)
                    gradientBound = Math.Sqrt(6);
                    break;
                case "neovius":
                    this.kind = 2;
                    // Each partial derivative is -sin x (3 + 4 cos y cos z), at most 7
                    gradientBound = 7 * Math.Sqrt(3);
                    break;
                case "iwp":
                    this.kind = 3;
                    // Each partial derivative is 2 sin x (2 cos x - cos y - cos z), at most 8
                    gradientBound = 8 * Math.Sqrt(3);
                    break;
                default:
                    throw new ArgumentException("the kind is \"p\", \"d\", \"neovius\" or \"iwp\"");
            }
            frequency = 2 * Math.PI / period;
            this.thickness = thickness;
            // The thickness is measured with the typical slope of f on the sheet (the root mean square of its gradient over the points
            // of the period with a small value), and the field says its true slope bound to the tracer: the sheet is as thick as asked
            // and no step of a ray is longer than the field allows
            double sum = 0, count = 0, step = 2 * Math.PI / 24, h = 1e-5;
            for (int i = 0; i < 24; ++i)
            {
                for (int j = 0; j < 24; ++j)
                {
                    for (int k = 0; k < 24; ++k)
                    {
                        double x = (i + 0.5) * step, y = (j + 0.5) * step, z = (k + 0.5) * step;
                        double f = Function(x, y, z);
                        if (Math.Abs(f) < 0.08 * RangeOf(this.kind))
                        {
                            double gx = (Function(x + h, y, z) - Function(x - h, y, z)) / (2 * h);
                            double gy = (Function(x, y + h, z) - Function(x, y - h, z)) / (2 * h);
                            double gz = (Function(x, y, z + h) - Function(x, y, z - h)) / (2 * h);
                            sum += gx * gx + gy * gy + gz * gz;
                            count += 1;
                        }
                    }
                }
            }
            typicalSlope = Math.Sqrt(sum / Math.Max(count, 1));
            inverseScale = 1 / (typicalSlope * frequency);
            lipschitz = gradientBound / typicalSlope;
        }

        // The largest value of |f| of each surface (p: 3, d: 4/sqrt(3)... taken from the formulas at the extremes)
        private static double RangeOf(int kind)
        {
            switch (kind)
            {
                case 0:
                    return 3;
                case 1:
                    return 2;
                case 2:
                    return 13;
                default:
                    return 6;
            }
        }

        public override double Lipschitz()
        {
            return lipschitz;
        }

        private double Function(double x, double y, double z)
        {
            double cx = Math.Cos(x), cy = Math.Cos(y), cz = Math.Cos(z);
            switch (kind)
            {
                case 0:
                    return cx + cy + cz;
                case 1:
                    {
                        double sx = Math.Sin(x), sy = Math.Sin(y), sz = Math.Sin(z);
                        return sx * sy * sz + sx * cy * cz + cx * sy * cz + cx * cy * sz;
                    }
                case 2:
                    return 3 * (cx + cy + cz) + 4 * cx * cy * cz;
                default:
                    return 2 * (cx * cy + cy * cz + cz * cx) - ((2 * cx * cx - 1) + (2 * cy * cy - 1) + (2 * cz * cz - 1));
            }
        }

        public override double Evaluate(SdfVector p)
        {
            return Math.Abs(Function(p.x * frequency, p.y * frequency, p.z * frequency)) * inverseScale - thickness;
        }

        public override Expression Compile(SdfCompileContext context, Expression x, Expression y, Expression z)
        {
            Expression ax = context.Define(context.Multiply(x, context.Constant(frequency)));
            Expression ay = context.Define(context.Multiply(y, context.Constant(frequency)));
            Expression az = context.Define(context.Multiply(z, context.Constant(frequency)));
            Expression cx = context.Define(context.Cos(ax)), cy = context.Define(context.Cos(ay)), cz = context.Define(context.Cos(az));
            Expression f;
            if (kind == 0)
            {
                f = context.Add(context.Add(cx, cy), cz);
            }
            else if (kind == 1)
            {
                Expression sx = context.Define(context.Sin(ax)), sy = context.Define(context.Sin(ay)), sz = context.Define(context.Sin(az));
                f = context.Add(context.Add(context.Add(context.Multiply(context.Multiply(sx, sy), sz), context.Multiply(context.Multiply(sx, cy), cz)),
                                            context.Multiply(context.Multiply(cx, sy), cz)), context.Multiply(context.Multiply(cx, cy), sz));
            }
            else if (kind == 2)
            {
                f = context.Add(context.Multiply(context.Constant(3), context.Add(context.Add(cx, cy), cz)),
                                context.Multiply(context.Constant(4), context.Multiply(context.Multiply(cx, cy), cz)));
            }
            else
            {
                Expression pairs = context.Add(context.Add(context.Multiply(cx, cy), context.Multiply(cy, cz)), context.Multiply(cz, cx));
                Expression one = context.Constant(1), two = context.Constant(2);
                Expression doubled = context.Add(context.Add(context.Subtract(context.Multiply(two, context.Multiply(cx, cx)), one),
                                                             context.Subtract(context.Multiply(two, context.Multiply(cy, cy)), one)),
                                                 context.Subtract(context.Multiply(two, context.Multiply(cz, cz)), one));
                f = context.Subtract(context.Multiply(two, pairs), doubled);
            }
            return context.Subtract(context.Multiply(context.Abs(f), context.Constant(inverseScale)), context.Constant(thickness));
        }

        private readonly int kind;
        private readonly double frequency, thickness, gradientBound, inverseScale, typicalSlope, lipschitz;
    }

    // SdfMandelbox Definition: the box fold and the ball fold of the Mandelbox (Tom Lowe), with the distance estimate of Rrrola, (length(v) - |scale - 1|) / |dr| - |scale|^(1 - iterations)
    public sealed class SdfMandelbox : SdfNode
    {
        public SdfMandelbox(double scale, int iterations, double extent, double minimumRadius, double fixedRadius, double foldingLimit, double safety)
        {
            if (iterations < 1 || !(extent > 0) || !(minimumRadius > 0) || !(fixedRadius >= minimumRadius) || !(foldingLimit > 0) || !(safety > 0))
            {
                throw new ArgumentException("iterations, extent, radii, folding limit and safety must be above 0, and the fixed radius at least the minimum one");
            }
            this.scale = scale;
            this.iterations = iterations;
            this.extent = extent;
            minimumSquared = minimumRadius * minimumRadius;
            fixedSquared = fixedRadius * fixedRadius;
            this.foldingLimit = foldingLimit;
            this.safety = safety;
        }

        public override Expression Compile(SdfCompileContext context, Expression x, Expression y, Expression z)
        {
            SdfScalar px = new SdfScalar(context, x), py = new SdfScalar(context, y), pz = new SdfScalar(context, z);
            SdfScalar vx = px, vy = py, vz = pz, dr = SdfScalar.Of(context, 1);
            SdfScalar active = SdfScalar.Of(context, 1);
            for (int i = 0; i < iterations; ++i)
            {
                SdfScalar wx = vx.Clamp(-foldingLimit, foldingLimit) * 2 - vx;
                SdfScalar wy = vy.Clamp(-foldingLimit, foldingLimit) * 2 - vy;
                SdfScalar wz = vz.Clamp(-foldingLimit, foldingLimit) * 2 - vz;
                SdfScalar r2 = wx * wx + wy * wy + wz * wz;
                double ratio = fixedSquared / minimumSquared;
                SdfScalar t = SdfScalar.Select(r2.Lt(minimumSquared), SdfScalar.Of(context, ratio), SdfScalar.Select(r2.Lt(fixedSquared), fixedSquared / r2, SdfScalar.Of(context, 1)));
                SdfScalar nx = scale * (wx * t) + px, ny = scale * (wy * t) + py, nz = scale * (wz * t) + pz;
                SdfScalar nd = dr * t * Math.Abs(scale) + 1;
                SdfCondition running = active.Gt(0.5);
                vx = SdfScalar.Select(running, nx, vx);
                vy = SdfScalar.Select(running, ny, vy);
                vz = SdfScalar.Select(running, nz, vz);
                dr = SdfScalar.Select(running, nd, dr);
                active = SdfScalar.Select(running & (nx * nx + ny * ny + nz * nz).Gt(1e8), 0, active);
            }
            return (((vx * vx + vy * vy + vz * vz).Sqrt() - Math.Abs(scale - 1)) / dr.Abs() - Math.Pow(Math.Abs(scale), 1 - iterations)).expression;
        }

        public override double Evaluate(SdfVector p)
        {
            double vx = p.x, vy = p.y, vz = p.z, dr = 1;
            for (int i = 0; i < iterations; ++i)
            {
                vx = Math.Min(Math.Max(vx, -foldingLimit), foldingLimit) * 2 - vx;
                vy = Math.Min(Math.Max(vy, -foldingLimit), foldingLimit) * 2 - vy;
                vz = Math.Min(Math.Max(vz, -foldingLimit), foldingLimit) * 2 - vz;
                double r2 = vx * vx + vy * vy + vz * vz;
                if (r2 < minimumSquared)
                {
                    double t = fixedSquared / minimumSquared;
                    vx *= t; vy *= t; vz *= t;
                    dr *= t;
                }
                else if (r2 < fixedSquared)
                {
                    double t = fixedSquared / r2;
                    vx *= t; vy *= t; vz *= t;
                    dr *= t;
                }
                vx = scale * vx + p.x;
                vy = scale * vy + p.y;
                vz = scale * vz + p.z;
                dr = dr * Math.Abs(scale) + 1;
                if (vx * vx + vy * vy + vz * vz > 1e8)
                {
                    break;
                }
            }
            // The estimate of Rrrola: the distance of the last point from the ball that the folds keep it in, over the derivative, less the
            // size that the last iteration cannot resolve; it is negative inside the set after a finite number of iterations
            return (Math.Sqrt(vx * vx + vy * vy + vz * vz) - Math.Abs(scale - 1)) / Math.Abs(dr) - Math.Pow(Math.Abs(scale), 1 - iterations);
        }

        public override double Lipschitz()
        {
            return 1 / safety;
        }

        public override bool IsRigorous()
        {
            return false;
        }

        public override bool Bounds(out SdfVector lower, out SdfVector upper, out bool grows)
        {
            lower = new SdfVector(-extent, -extent, -extent);
            upper = new SdfVector(extent, extent, extent);
            grows = false;
            return true;
        }

        private readonly double scale, extent, minimumSquared, fixedSquared, foldingLimit, safety;
        private readonly int iterations;
    }

    // SdfSierpinski Definition: the solid tetrahedron with the corners (1, 1, 1), (-1, -1, 1), (1, -1, -1), (-1, 1, -1) with the
    // copy at every corner at half its size, to the given depth. The point is folded onto the part of space where the corner (1, 1, 1)
    // is nearest and scaled by the factor about that corner, and after the depth the value is the distance to the tetrahedron
    // divided by the factor of the depth: folds do not stretch and each scaling stretches by the factor, so the field is 1-Lipschitz.
    public sealed class SdfSierpinski : SdfNode
    {
        public SdfSierpinski(int iterations, double scale)
        {
            if (iterations < 0 || iterations > 24 || !(scale > 1))
            {
                throw new ArgumentException("the depth is from 0 to 24, and the scale above 1");
            }
            this.iterations = iterations;
            this.scale = scale;
            inverseScale = Math.Pow(scale, -iterations);
        }

        public override Expression Compile(SdfCompileContext context, Expression x, Expression y, Expression z)
        {
            SdfScalar px = new SdfScalar(context, x), py = new SdfScalar(context, y), pz = new SdfScalar(context, z);
            for (int i = 0; i < iterations; ++i)
            {
                SdfCondition first = (px + py).Lt(0);
                SdfScalar x1 = SdfScalar.Select(first, -py, px), y1 = SdfScalar.Select(first, -px, py);
                SdfCondition second = (x1 + pz).Lt(0);
                SdfScalar x2 = SdfScalar.Select(second, -pz, x1), z2 = SdfScalar.Select(second, -x1, pz);
                SdfCondition third = (y1 + z2).Lt(0);
                SdfScalar y3 = SdfScalar.Select(third, -z2, y1), z3 = SdfScalar.Select(third, -y1, z2);
                px = x2 * scale - (scale - 1);
                py = y3 * scale - (scale - 1);
                pz = z3 * scale - (scale - 1);
            }
            SdfScalar d = (-px - py - pz).Max(px + py - pz).Max((-px + py + pz).Max(px - py + pz)) - 1;
            return (d * 0.57735026918962576451 * inverseScale).expression;
        }

        public override double Evaluate(SdfVector p)
        {
            double x = p.x, y = p.y, z = p.z;
            for (int i = 0; i < iterations; ++i)
            {
                double t;
                if (x + y < 0)
                {
                    t = -y;
                    y = -x;
                    x = t;
                }
                if (x + z < 0)
                {
                    t = -z;
                    z = -x;
                    x = t;
                }
                if (y + z < 0)
                {
                    t = -z;
                    z = -y;
                    y = t;
                }
                x = x * scale - (scale - 1);
                y = y * scale - (scale - 1);
                z = z * scale - (scale - 1);
            }
            // The distance to the tetrahedron from the faces: the planes (+-x +-y +-z = 1) with an odd number of minus signs
            double d = Math.Max(Math.Max(-x - y - z, x + y - z), Math.Max(-x + y + z, x - y + z)) - 1;
            return d * 0.57735026918962576451 * inverseScale;
        }

        public override bool Bounds(out SdfVector lower, out SdfVector upper, out bool grows)
        {
            lower = new SdfVector(-1, -1, -1);
            upper = new SdfVector(1, 1, 1);
            grows = false;
            return true;
        }

        private readonly int iterations;
        private readonly double scale, inverseScale;
    }

    // SdfStepBlend Definition: the stairs and the columns of hg_sdf (Mercury) over the width r with n steps or columns. The
    // intersection and the difference are the union of the negated fields, as for every blend of the system.
    public sealed class SdfStepBlend : SdfNode
    {
        public SdfStepBlend(SdfNode a, SdfNode b, double width, int steps, bool columns, int operation)
        {
            if (!(width > 0) || steps < 1)
            {
                throw new ArgumentException("the width must be above 0 and the number of steps at least 1");
            }
            this.a = a;
            this.b = b;
            this.width = width;
            this.steps = steps;
            this.columns = columns;
            this.operation = operation;
        }

        private static double Modulo(double x, double y)
        {
            return x - y * Math.Floor(x / y);
        }

        private static double StairsUnion(double a, double b, double r, double n)
        {
            double s = r / n, u = b - r;
            return Math.Min(Math.Min(a, b), 0.5 * (u + a + Math.Abs(Modulo(u - a + s, 2 * s) - s)));
        }

        private static double ColumnsUnion(double a, double b, double r, double n)
        {
            if (!(a < r && b < r))
            {
                return Math.Min(a, b);
            }
            double columnRadius = r * Math.Sqrt(2) / ((n - 1) * 2 + Math.Sqrt(2));
            // A turn of 45 degrees, then to the diagonal that the columns stand on
            double px = (a + b) * Math.Sqrt(0.5), py = (b - a) * Math.Sqrt(0.5);
            px -= Math.Sqrt(2) / 2 * r;
            px += columnRadius * Math.Sqrt(2);
            if (n % 2 == 1)
            {
                py += columnRadius;
            }
            double half = columnRadius;
            py = Modulo(py + half, columnRadius * 2) - half;
            double result = Math.Sqrt(px * px + py * py) - columnRadius;
            result = Math.Min(result, px);
            result = Math.Min(result, a);
            return Math.Min(result, b);
        }

        private double Union(double da, double db)
        {
            return columns ? ColumnsUnion(da, db, width, steps) : StairsUnion(da, db, width, steps);
        }

        private static SdfScalar Floored(SdfScalar x, double y)
        {
            return x - y * (x / y).Floor();
        }

        private static SdfScalar StairsUnionCompiled(SdfScalar a, SdfScalar b, double r, double n)
        {
            double s = r / n;
            SdfScalar u = b - r;
            return a.Min(b).Min(0.5 * (u + a + (Floored(u - a + s, 2 * s) - s).Abs()));
        }

        private static SdfScalar ColumnsUnionCompiled(SdfScalar a, SdfScalar b, double r, double n)
        {
            double columnRadius = r * Math.Sqrt(2) / ((n - 1) * 2 + Math.Sqrt(2));
            SdfScalar px = (a + b) * Math.Sqrt(0.5), py = (b - a) * Math.Sqrt(0.5);
            px = px - Math.Sqrt(2) / 2 * r;
            px = px + columnRadius * Math.Sqrt(2);
            if (n % 2 == 1)
            {
                py = py + columnRadius;
            }
            double half = columnRadius;
            py = Floored(py + half, columnRadius * 2) - half;
            SdfScalar result = (px * px + py * py).Sqrt() - columnRadius;
            result = result.Min(px).Min(a).Min(b);
            return SdfScalar.Select(a.Lt(r) & b.Lt(r), result, a.Min(b));
        }

        private SdfScalar UnionCompiled(SdfScalar da, SdfScalar db)
        {
            return columns ? ColumnsUnionCompiled(da, db, width, steps) : StairsUnionCompiled(da, db, width, steps);
        }

        public override Expression Compile(SdfCompileContext context, Expression x, Expression y, Expression z)
        {
            SdfScalar da = new SdfScalar(context, context.Define(context.Compile(a, x, y, z)));
            SdfScalar db = new SdfScalar(context, context.Define(context.Compile(b, x, y, z)));
            if (operation == 0)
            {
                return UnionCompiled(da, db).expression;
            }
            if (operation == 1)
            {
                return (-UnionCompiled(-da, -db)).expression;
            }
            return (-UnionCompiled(-da, db)).expression;
        }

        public override double Evaluate(SdfVector p)
        {
            double da = a.Evaluate(p), db = b.Evaluate(p);
            if (operation == 0)
            {
                return Union(da, db);
            }
            if (operation == 1)
            {
                return -Union(-da, -db);
            }
            return -Union(-da, db);
        }

        // The slope: the stairs add half of one operand to the other, the columns turn the pair by 45 degrees
        public override double Lipschitz()
        {
            return Math.Max(a.Lipschitz(), b.Lipschitz()) * 1.5;
        }

        public override bool IsRigorous()
        {
            return a.IsRigorous() && b.IsRigorous();
        }

        public override int NodeCount()
        {
            return 1 + a.NodeCount() + b.NodeCount();
        }

        public override void Weights(SdfVector p, SdfWeights w, double weight)
        {
            double da = a.Evaluate(p), db = operation == 2 ? -b.Evaluate(p) : b.Evaluate(p);
            if (operation == 1 ? da >= db : da <= db)
            {
                a.Weights(p, w, weight);
            }
            else
            {
                b.Weights(p, w, weight);
            }
        }

        // The union is below the minimum by less than the width; the intersection above the maximum; the difference keeps a
        public override bool Bounds(out SdfVector lower, out SdfVector upper, out bool grows)
        {
            if (operation == 1)
            {
                return SdfExtent.Overlap(a, b, out lower, out upper, out grows);
            }
            if (operation == 2)
            {
                return a.Bounds(out lower, out upper, out grows);
            }
            if (!SdfExtent.Merge(a, b, out lower, out upper, out grows) || !grows)
            {
                return SdfExtent.None(out lower, out upper, out grows);
            }
            SdfExtent.Expand(ref lower, ref upper, width);
            grows = false;
            return true;
        }

        private readonly SdfNode a, b;
        private readonly double width;
        private readonly int steps, operation;
        private readonly bool columns;
    }

    // SdfApollonian Definition: the Apollonian packing as the repeated inversion of the cell [-1, 1]^3 in a sphere (the fractal of
    // Inigo Quilez): the point is folded into the cell, and inverted in the sphere of radius sqrt(s), which scales the distance,
    // then the distance to the plane y = 0 (which the spheres of the packing touch) divided by the scale is the estimate. The
    // field repeats with the period 2 along every axis, so it is used inside a bounding shape (intersect it with a sphere).
    public sealed class SdfApollonian : SdfNode
    {
        public SdfApollonian(int iterations, double inversionScale, double thickness, double safety)
        {
            if (iterations < 1 || !(inversionScale > 0) || !(safety > 0))
            {
                throw new ArgumentException("the iterations, the inversion scale and the safety must be above 0");
            }
            this.iterations = iterations;
            this.inversionScale = inversionScale;
            this.thickness = thickness;
            this.safety = safety;
        }

        public override Expression Compile(SdfCompileContext context, Expression x, Expression y, Expression z)
        {
            SdfScalar px = new SdfScalar(context, x), py = new SdfScalar(context, y), pz = new SdfScalar(context, z);
            SdfScalar scale = SdfScalar.Of(context, 1);
            for (int i = 0; i < iterations; ++i)
            {
                SdfScalar ux = 0.5 * px + 0.5, uy = 0.5 * py + 0.5, uz = 0.5 * pz + 0.5;
                px = -1 + 2 * (ux - ux.Floor());
                py = -1 + 2 * (uy - uy.Floor());
                pz = -1 + 2 * (uz - uz.Floor());
                SdfScalar k = inversionScale / (px * px + py * py + pz * pz).Max(1e-300);
                px = px * k;
                py = py * k;
                pz = pz * k;
                scale = scale * k;
            }
            return (0.25 * py.Abs() / scale - thickness).expression;
        }

        public override double Evaluate(SdfVector p)
        {
            double x = p.x, y = p.y, z = p.z, scale = 1;
            for (int i = 0; i < iterations; ++i)
            {
                x = -1 + 2 * Fraction(0.5 * x + 0.5);
                y = -1 + 2 * Fraction(0.5 * y + 0.5);
                z = -1 + 2 * Fraction(0.5 * z + 0.5);
                double k = inversionScale / Math.Max(x * x + y * y + z * z, 1e-300);
                x *= k;
                y *= k;
                z *= k;
                scale *= k;
            }
            return 0.25 * Math.Abs(y) / scale - thickness;
        }

        private static double Fraction(double v)
        {
            return v - Math.Floor(v);
        }

        public override double Lipschitz()
        {
            return 1 / safety;
        }

        public override bool IsRigorous()
        {
            return false;
        }

        private readonly int iterations;
        private readonly double inversionScale, thickness, safety;
    }

}
