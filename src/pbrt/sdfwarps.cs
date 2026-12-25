// (not in pbrt-v4) sdfwarps.cs
//
// Warps of space and the repeats of a shape that are made of reflections and rotations:
//
//   shear(a, xy, xz, yx, yz, zx, zy)              moves the shape by x += xy y + xz z, y += yx x + yz z, z += zx x + zy y
//   wave(a, "y", "x", amplitude, wavelength [, phase])   moves the shape along the first axis by amplitude sin(2 pi t / wavelength + phase)
//                                                  where t is the coordinate along the second one (degrees for the phase)
//   invert(a [, radius [, cx, cy, cz]])            the inversion of the shape in the sphere of the radius about the center
//   swirl(a, degrees, radius)                      turns the shape about the y axis by degrees (1 - r / radius)^2 at the distance r from it
//   kaleido(a, sides)                              the shape with the mirror symmetry of a regular polygon (2 sides copies about the y axis)
//   polar(a, sides)                                sides copies of the shape turned about the y axis
//   mirrorrepeat(a, px, py, pz)                    the shape reflected in the walls of cells px, py, pz wide, centered on the origin
//                                                  (0 leaves an axis alone), without end
//   lattice(a, nx, ny, nz, ax,ay,az, bx,by,bz, cx,cy,cz)   nx ny nz copies of the shape, the copy i, j, k moved by i A + j B + k C
//                                                  (a limited repeat in which A, B and C can be any vectors: a brick bond, a skewed
//                                                  or a stepped stack; an axis of 1 copy leaves its vector without a use)
//
// The copies are never cut off at the walls of their cells: every copy that can be the nearest is looked at, nearest first, and a
// copy is only left out when the distance to its bounding ball already says that it cannot be nearer (the neighbourhood and the cap
// of Magniez and Zanni, "Improving spatial domain repetition of implicit surfaces", 2026, which sdf.cs applies to repeat).

using System;
using System.Linq.Expressions;

namespace pbrt
{

    // Small helpers of the nodes below
    public static class SdfWarpMath
    {
        public static double Component(SdfVector p, int axis)
        {
            return axis == 0 ? p.x : (axis == 1 ? p.y : p.z);
        }

        public static SdfVector With(SdfVector p, int axis, double value)
        {
            return axis == 0 ? new SdfVector(value, p.y, p.z) : (axis == 1 ? new SdfVector(p.x, value, p.z) : new SdfVector(p.x, p.y, value));
        }

        public static SdfVector Apply(double[] m, SdfVector p)
        {
            return new SdfVector(m[0] * p.x + m[1] * p.y + m[2] * p.z, m[3] * p.x + m[4] * p.y + m[5] * p.z, m[6] * p.x + m[7] * p.y + m[8] * p.z);
        }

        public static SdfVector ApplyTransposed(double[] m, SdfVector p)
        {
            return new SdfVector(m[0] * p.x + m[3] * p.y + m[6] * p.z, m[1] * p.x + m[4] * p.y + m[7] * p.z, m[2] * p.x + m[5] * p.y + m[8] * p.z);
        }

        public static double Determinant(double[] m)
        {
            return m[0] * (m[4] * m[8] - m[5] * m[7]) - m[1] * (m[3] * m[8] - m[5] * m[6]) + m[2] * (m[3] * m[7] - m[4] * m[6]);
        }

        // The inverse of a matrix of 9 numbers (row by row); the matrix must have a determinant
        public static double[] Invert(double[] m)
        {
            double determinant = Determinant(m);
            return new double[] {
                (m[4] * m[8] - m[5] * m[7]) / determinant, (m[2] * m[7] - m[1] * m[8]) / determinant, (m[1] * m[5] - m[2] * m[4]) / determinant,
                (m[5] * m[6] - m[3] * m[8]) / determinant, (m[0] * m[8] - m[2] * m[6]) / determinant, (m[2] * m[3] - m[0] * m[5]) / determinant,
                (m[3] * m[7] - m[4] * m[6]) / determinant, (m[1] * m[6] - m[0] * m[7]) / determinant, (m[0] * m[4] - m[1] * m[3]) / determinant };
        }

        // An upper bound of the largest stretch of a matrix: sqrt(largest sum of a row * largest sum of a column) of the absolute values
        public static double StretchBound(double[] m)
        {
            double row = 0, column = 0;
            for (int i = 0; i < 3; ++i)
            {
                row = Math.Max(row, Math.Abs(m[3 * i]) + Math.Abs(m[3 * i + 1]) + Math.Abs(m[3 * i + 2]));
                column = Math.Max(column, Math.Abs(m[i]) + Math.Abs(m[3 + i]) + Math.Abs(m[6 + i]));
            }
            return Math.Sqrt(row * column);
        }

        // The largest stretch of [[1, 0], [s, 1]]: how much a field can be stretched by a map whose derivative is the identity
        // plus s in one place off the diagonal
        public static double ShearStretch(double s)
        {
            s = Math.Abs(s);
            return 0.5 * (s + Math.Sqrt(s * s + 4));
        }

        // The box that holds the eight corners of the box mapped by a matrix
        public static void MappedBox(double[] m, SdfVector lower, SdfVector upper, out SdfVector mappedLower, out SdfVector mappedUpper)
        {
            double minX = double.PositiveInfinity, minY = double.PositiveInfinity, minZ = double.PositiveInfinity;
            double maxX = double.NegativeInfinity, maxY = double.NegativeInfinity, maxZ = double.NegativeInfinity;
            for (int corner = 0; corner < 8; ++corner)
            {
                SdfVector point = Apply(m, new SdfVector((corner & 1) != 0 ? upper.x : lower.x, (corner & 2) != 0 ? upper.y : lower.y,
                                                          (corner & 4) != 0 ? upper.z : lower.z));
                minX = Math.Min(minX, point.x); minY = Math.Min(minY, point.y); minZ = Math.Min(minZ, point.z);
                maxX = Math.Max(maxX, point.x); maxY = Math.Max(maxY, point.y); maxZ = Math.Max(maxZ, point.z);
            }
            mappedLower = new SdfVector(minX, minY, minZ);
            mappedUpper = new SdfVector(maxX, maxY, maxZ);
        }

        // The ball that holds the box of a field whose value is at least the distance to that box outside it (the value, less the
        // radius, then bounds the distance to the copies of the field that are moved by isometries from below): false for a field
        // that does not have such a box
        public static bool BallOf(SdfNode child, out SdfVector center, out double radius)
        {
            if (child.Bounds(out SdfVector lower, out SdfVector upper, out bool grows) && grows)
            {
                center = new SdfVector(0.5 * (lower.x + upper.x), 0.5 * (lower.y + upper.y), 0.5 * (lower.z + upper.z));
                radius = 0.5 * (upper - lower).Length() * (1 + 1e-12) + 1e-12;
                return true;
            }
            center = new SdfVector(0, 0, 0);
            radius = 0;
            return false;
        }
    }

    // SdfShear Definition
    public sealed class SdfShear : SdfNode
    {
        public SdfShear(SdfNode child, double xy, double xz, double yx, double yz, double zx, double zy)
        {
            this.child = child;
            forward = new double[] { 1, xy, xz, yx, 1, yz, zx, zy, 1 };
            if (!(Math.Abs(SdfWarpMath.Determinant(forward)) > 1e-6))
            {
                throw new ArgumentException("the shear folds space flat");
            }
            // The field reads the child where the shear would have moved that point from
            inverse = SdfWarpMath.Invert(forward);
            stretch = SdfWarpMath.StretchBound(inverse);
        }

        public override double Evaluate(SdfVector p)
        {
            return child.Evaluate(SdfWarpMath.Apply(inverse, p));
        }

        public override SdfVector AnalyticGradient(SdfVector p, double h)
        {
            return SdfWarpMath.ApplyTransposed(inverse, child.AnalyticGradient(SdfWarpMath.Apply(inverse, p), h));
        }

        public override Expression Compile(SdfCompileContext context, Expression x, Expression y, Expression z)
        {
            Expression[] mapped = new Expression[3];
            for (int row = 0; row < 3; ++row)
            {
                mapped[row] = context.Define(context.Add(context.Add(context.Multiply(context.Constant(inverse[3 * row]), x),
                                                                       context.Multiply(context.Constant(inverse[3 * row + 1]), y)),
                                                         context.Multiply(context.Constant(inverse[3 * row + 2]), z)));
            }
            return context.Compile(child, mapped[0], mapped[1], mapped[2]);
        }

        public override double Lipschitz()
        {
            return child.Lipschitz() * stretch;
        }

        public override double Lipschitz(SdfVector center, double radius)
        {
            return Math.Min(child.Lipschitz(SdfWarpMath.Apply(inverse, center), radius * stretch) * stretch, Lipschitz());
        }

        public override bool HasLocalBounds()
        {
            return child.HasLocalBounds();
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
            child.Weights(SdfWarpMath.Apply(inverse, p), w, weight);
        }

        public override bool Bounds(out SdfVector lower, out SdfVector upper, out bool grows)
        {
            if (!child.Bounds(out SdfVector childLower, out SdfVector childUpper, out bool childGrows))
            {
                return SdfExtent.None(out lower, out upper, out grows);
            }
            SdfWarpMath.MappedBox(forward, childLower, childUpper, out lower, out upper);
            grows = false;
            return true;
        }

        private readonly SdfNode child;
        private readonly double[] forward, inverse;
        private readonly double stretch;
    }

    // SdfWave Definition
    public sealed class SdfWave : SdfNode
    {
        public SdfWave(SdfNode child, int displaced, int along, double amplitude, double wavelength, double phaseDegrees)
        {
            if (displaced == along)
            {
                throw new ArgumentException("the two axes must differ");
            }
            if (!(wavelength > 0))
            {
                throw new ArgumentException("the wavelength must be above 0");
            }
            this.child = child;
            this.displaced = displaced;
            this.along = along;
            this.amplitude = amplitude;
            frequency = 2 * Math.PI / wavelength;
            phase = phaseDegrees * Math.PI / 180;
            stretch = SdfWarpMath.ShearStretch(amplitude * frequency);
        }

        public override double Evaluate(SdfVector p)
        {
            double t = SdfWarpMath.Component(p, along);
            return child.Evaluate(SdfWarpMath.With(p, displaced, SdfWarpMath.Component(p, displaced) - amplitude * Math.Sin(frequency * t + phase)));
        }

        public override SdfVector AnalyticGradient(SdfVector p, double h)
        {
            double t = SdfWarpMath.Component(p, along);
            SdfVector q = SdfWarpMath.With(p, displaced, SdfWarpMath.Component(p, displaced) - amplitude * Math.Sin(frequency * t + phase));
            SdfVector g = child.AnalyticGradient(q, h);
            return SdfWarpMath.With(g, along, SdfWarpMath.Component(g, along) -
                                    SdfWarpMath.Component(g, displaced) * amplitude * frequency * Math.Cos(frequency * t + phase));
        }

        public override Expression Compile(SdfCompileContext context, Expression x, Expression y, Expression z)
        {
            Expression[] point = new Expression[] { x, y, z };
            Expression angle = context.Define(context.Add(context.Multiply(context.Constant(frequency), point[along]), context.Constant(phase)));
            point[displaced] = context.Define(context.Subtract(point[displaced], context.Multiply(context.Constant(amplitude), context.Sin(angle))));
            return context.Compile(child, point[0], point[1], point[2]);
        }

        public override double Lipschitz()
        {
            return child.Lipschitz() * stretch;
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
            double t = SdfWarpMath.Component(p, along);
            child.Weights(SdfWarpMath.With(p, displaced, SdfWarpMath.Component(p, displaced) - amplitude * Math.Sin(frequency * t + phase)), w, weight);
        }

        public override bool Bounds(out SdfVector lower, out SdfVector upper, out bool grows)
        {
            if (!child.Bounds(out lower, out upper, out grows))
            {
                return false;
            }
            double reach = Math.Abs(amplitude);
            lower = SdfWarpMath.With(lower, displaced, SdfWarpMath.Component(lower, displaced) - reach);
            upper = SdfWarpMath.With(upper, displaced, SdfWarpMath.Component(upper, displaced) + reach);
            grows = false;
            return true;
        }

        private readonly SdfNode child;
        private readonly int displaced, along;
        private readonly double amplitude, frequency, phase, stretch;
    }

    // SdfInversion Definition: the inversion of a shape in a sphere, p -> c + R^2 (p - c) / |p - c|^2. A conformal map stretches
    // distances by R^2 / |p - c|^2 at p, so the child read at the mapped point is scaled by |p - c|^2 / R^2, which makes the field
    // the distance to the inverted shape up to the first order. The field is only a bound of the distance inside the domain
    // (domainRadius from the center of the sphere): its slope is bounded by the value of the child at the center of its box and the
    // slope of the child, as in Lipschitz().
    public sealed class SdfInversion : SdfNode
    {
        private const double TinySquared = 1e-24;

        public SdfInversion(SdfNode child, double radius, SdfVector center, double domainRadius)
        {
            if (!(radius > 0))
            {
                throw new ArgumentException("the radius must be above 0");
            }
            this.child = child;
            radiusSquared = radius * radius;
            inverseRadiusSquared = 1 / radiusSquared;
            this.center = center;
            this.domainRadius = domainRadius;
            // The reference point of the bound of the child: the center of its box, or the center of the inversion
            SdfVector reference = center;
            if (child.Bounds(out SdfVector lower, out SdfVector upper, out bool grows))
            {
                reference = new SdfVector(0.5 * (lower.x + upper.x), 0.5 * (lower.y + upper.y), 0.5 * (lower.z + upper.z));
            }
            referenceValue = Math.Abs(child.Evaluate(reference));
            referenceDistance = (center - reference).Length();
        }

        public override double Evaluate(SdfVector p)
        {
            SdfVector d = p - center;
            double squared = Math.Max(d.x * d.x + d.y * d.y + d.z * d.z, TinySquared);
            double scale = radiusSquared / squared;
            return child.Evaluate(new SdfVector(center.x + d.x * scale, center.y + d.y * scale, center.z + d.z * scale)) * (squared * inverseRadiusSquared);
        }

        public override Expression Compile(SdfCompileContext context, Expression x, Expression y, Expression z)
        {
            Expression dx = context.Define(context.Subtract(x, context.Constant(center.x)));
            Expression dy = context.Define(context.Subtract(y, context.Constant(center.y)));
            Expression dz = context.Define(context.Subtract(z, context.Constant(center.z)));
            Expression squared = context.Define(context.Max(context.Add(context.Add(context.Multiply(dx, dx), context.Multiply(dy, dy)),
                                                                        context.Multiply(dz, dz)), context.Constant(TinySquared)));
            Expression scale = context.Define(context.Divide(context.Constant(radiusSquared), squared));
            Expression nx = context.Define(context.Add(context.Constant(center.x), context.Multiply(dx, scale)));
            Expression ny = context.Define(context.Add(context.Constant(center.y), context.Multiply(dy, scale)));
            Expression nz = context.Define(context.Add(context.Constant(center.z), context.Multiply(dz, scale)));
            return context.Multiply(context.Compile(child, nx, ny, nz), context.Multiply(squared, context.Constant(inverseRadiusSquared)));
        }

        // |grad f| <= L + 2 rho |g(p')| / R^2, with |g(p')| <= |g(b)| + L (R^2 / rho + |c - b|) for the child's slope L and its value at b
        private double Slope(double nearest, double farthest)
        {
            double lipschitz = child.Lipschitz();
            return lipschitz + 2 * farthest * (referenceValue + lipschitz * (radiusSquared / nearest + referenceDistance)) * inverseRadiusSquared;
        }

        public override double Lipschitz()
        {
            double lipschitz = child.Lipschitz();
            // rho |g(p')| stays below domainRadius (|g(b)| + L |c - b|) + L R^2 however near the center is
            return lipschitz + 2 * (domainRadius * (referenceValue + lipschitz * referenceDistance) + lipschitz * radiusSquared) * inverseRadiusSquared;
        }

        public override double Lipschitz(SdfVector p, double ball)
        {
            double rho = (p - center).Length();
            if (rho - ball <= 1e-9)
            {
                return Lipschitz();
            }
            return Math.Min(Slope(rho - ball, rho + ball), Lipschitz());
        }

        public override bool HasLocalBounds()
        {
            return true;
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
            SdfVector d = p - center;
            double squared = Math.Max(d.x * d.x + d.y * d.y + d.z * d.z, TinySquared);
            child.Weights(center + d * (radiusSquared / squared), w, weight);
        }

        // The image of the ball about the box of the child, which is a ball again when the center of the inversion is outside it
        public override bool Bounds(out SdfVector lower, out SdfVector upper, out bool grows)
        {
            if (!child.Bounds(out SdfVector childLower, out SdfVector childUpper, out bool childGrows))
            {
                return SdfExtent.None(out lower, out upper, out grows);
            }
            SdfVector middle = new SdfVector(0.5 * (childLower.x + childUpper.x), 0.5 * (childLower.y + childUpper.y), 0.5 * (childLower.z + childUpper.z));
            double ball = 0.5 * (childUpper - childLower).Length() * (1 + 1e-12);
            double distance = (middle - center).Length();
            if (!(distance > ball * (1 + 1e-9)))
            {
                return SdfExtent.None(out lower, out upper, out grows);
            }
            double denominator = distance * distance - ball * ball;
            SdfVector imageCenter = center + (middle - center) * (radiusSquared / denominator);
            double imageRadius = radiusSquared * ball / denominator;
            lower = new SdfVector(imageCenter.x - imageRadius, imageCenter.y - imageRadius, imageCenter.z - imageRadius);
            upper = new SdfVector(imageCenter.x + imageRadius, imageCenter.y + imageRadius, imageCenter.z + imageRadius);
            grows = false;
            return true;
        }

        private readonly SdfNode child;
        private readonly double radiusSquared, inverseRadiusSquared, domainRadius, referenceValue, referenceDistance;
        private readonly SdfVector center;
    }

    // SdfSwirl Definition
    public sealed class SdfSwirl : SdfNode
    {
        public SdfSwirl(SdfNode child, double degrees, double radius)
        {
            if (!(radius > 0))
            {
                throw new ArgumentException("the radius must be above 0");
            }
            this.child = child;
            turn = degrees * Math.PI / 180;
            this.radius = radius;
            inverseRadius = 1 / radius;
            // The angle falls as turn (1 - r / R)^2, so the part of the map across the circles has the slope r times its derivative,
            // 2 turn r (1 - r / R) / R, which is at most turn / 2 (at r = R / 2)
            stretch = SdfWarpMath.ShearStretch(0.5 * turn);
        }

        public override double Evaluate(SdfVector p)
        {
            double r = Math.Sqrt(p.x * p.x + p.z * p.z);
            double t = Math.Max(1 - r * inverseRadius, 0);
            double angle = -turn * t * t;
            double c = Math.Cos(angle), s = Math.Sin(angle);
            return child.Evaluate(new SdfVector(c * p.x + s * p.z, p.y, c * p.z - s * p.x));
        }

        public override Expression Compile(SdfCompileContext context, Expression x, Expression y, Expression z)
        {
            Expression r = context.Define(context.Sqrt(context.Add(context.Multiply(x, x), context.Multiply(z, z))));
            Expression t = context.Define(context.Max(context.Subtract(context.Constant(1), context.Multiply(r, context.Constant(inverseRadius))), context.Constant(0)));
            Expression angle = context.Define(context.Multiply(context.Constant(-turn), context.Multiply(t, t)));
            Expression c = context.Define(context.Cos(angle));
            Expression s = context.Define(context.Sin(angle));
            Expression nx = context.Define(context.Add(context.Multiply(c, x), context.Multiply(s, z)));
            Expression nz = context.Define(context.Subtract(context.Multiply(c, z), context.Multiply(s, x)));
            return context.Compile(child, nx, y, nz);
        }

        public override double Lipschitz()
        {
            return child.Lipschitz() * stretch;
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
            double r = Math.Sqrt(p.x * p.x + p.z * p.z);
            double t = Math.Max(1 - r * inverseRadius, 0);
            double angle = -turn * t * t;
            double c = Math.Cos(angle), s = Math.Sin(angle);
            child.Weights(new SdfVector(c * p.x + s * p.z, p.y, c * p.z - s * p.x), w, weight);
        }

        // A turn about y keeps the height and the distance from the axis
        public override bool Bounds(out SdfVector lower, out SdfVector upper, out bool grows)
        {
            if (!child.Bounds(out lower, out upper, out grows))
            {
                return false;
            }
            double reach = SdfExtent.Reach(lower.x, upper.x, lower.z, upper.z);
            lower = new SdfVector(-reach, lower.y, -reach);
            upper = new SdfVector(reach, upper.y, reach);
            grows = false;
            return true;
        }

        private readonly SdfNode child;
        private readonly double turn, radius, inverseRadius, stretch;
    }

    // SdfPolarSymmetry Definition: the union of the copies of a shape that a group of rotations about the y axis (and, for
    // kaleido, the reflections that go with them) makes of it; the field is the least of the values of the child at the images of
    // the point by the group. A copy is only asked when its bounding ball does not already say that it is no nearer than the
    // nearest found, so a point mostly costs the value of the child at one or two images.
    public sealed class SdfPolarSymmetry : SdfNode
    {
        private const int MaximumSides = 128;

        public SdfPolarSymmetry(SdfNode child, int sides, bool mirrored)
        {
            if (sides < 1 || sides > MaximumSides)
            {
                throw new ArgumentException("the number of sides is from 1 to " + MaximumSides);
            }
            this.child = child;
            this.sides = sides;
            this.mirrored = mirrored;
            fast = SdfCompiledNode.Compile(child);
            count = mirrored ? 2 * sides : sides;
            matrices = new double[9 * count];
            for (int i = 0; i < sides; ++i)
            {
                double angle = 2 * Math.PI * i / sides, c = Math.Cos(angle), s = Math.Sin(angle);
                // Turn about y, then (for the second half) a reflection of z before it
                double[] turn = { c, 0, s, 0, 1, 0, -s, 0, c };
                for (int j = 0; j < 9; ++j)
                {
                    matrices[9 * i + j] = turn[j];
                }
                if (mirrored)
                {
                    for (int row = 0; row < 3; ++row)
                    {
                        matrices[9 * (sides + i) + 3 * row] = turn[3 * row];
                        matrices[9 * (sides + i) + 3 * row + 1] = turn[3 * row + 1];
                        matrices[9 * (sides + i) + 3 * row + 2] = -turn[3 * row + 2];
                    }
                }
            }
            prunable = SdfWarpMath.BallOf(child, out SdfVector ballCenter, out ballRadius);
            centers = new SdfVector[count];
            for (int i = 0; i < count; ++i)
            {
                // The copy that the image i of the point is looked up in lies where the matrix takes it back from
                centers[i] = prunable ? Transposed(i, ballCenter) : ballCenter;
            }
        }

        private SdfVector Transposed(int index, SdfVector v)
        {
            int o = 9 * index;
            return new SdfVector(matrices[o] * v.x + matrices[o + 3] * v.y + matrices[o + 6] * v.z,
                                 matrices[o + 1] * v.x + matrices[o + 4] * v.y + matrices[o + 7] * v.z,
                                 matrices[o + 2] * v.x + matrices[o + 5] * v.y + matrices[o + 8] * v.z);
        }

        private SdfVector Image(int index, SdfVector p)
        {
            int o = 9 * index;
            return new SdfVector(matrices[o] * p.x + matrices[o + 1] * p.y + matrices[o + 2] * p.z,
                                 matrices[o + 3] * p.x + matrices[o + 4] * p.y + matrices[o + 5] * p.z,
                                 matrices[o + 6] * p.x + matrices[o + 7] * p.y + matrices[o + 8] * p.z);
        }

        public override double Evaluate(SdfVector p)
        {
            if (!prunable)
            {
                double least = double.PositiveInfinity;
                for (int i = 0; i < count; ++i)
                {
                    least = Math.Min(least, fast.Evaluate(Image(i, p)));
                }
                return least;
            }
            Span<double> gaps = stackalloc double[count];
            int nearest = 0;
            for (int i = 0; i < count; ++i)
            {
                gaps[i] = (p - centers[i]).Length() - ballRadius;
                if (gaps[i] < gaps[nearest])
                {
                    nearest = i;
                }
            }
            double best = fast.Evaluate(Image(nearest, p));
            for (int i = 0; i < count; ++i)
            {
                if (i != nearest && gaps[i] < best)
                {
                    best = Math.Min(best, fast.Evaluate(Image(i, p)));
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
            for (int i = 0; i < count; ++i)
            {
                double value = child.Evaluate(Image(i, p));
                if (value < best)
                {
                    best = value;
                    nearest = i;
                }
            }
            child.Weights(Image(nearest, p), w, weight);
        }

        // The copies are the child turned about y: the distance from the axis and the heights stay
        public override bool Bounds(out SdfVector lower, out SdfVector upper, out bool grows)
        {
            if (!child.Bounds(out lower, out upper, out grows))
            {
                return false;
            }
            double reach = SdfExtent.Reach(lower.x, upper.x, lower.z, upper.z);
            lower = new SdfVector(-reach, lower.y, -reach);
            upper = new SdfVector(reach, upper.y, reach);
            return true;
        }

        private readonly SdfNode child, fast;
        private readonly int sides, count;
        private readonly bool mirrored, prunable;
        private readonly double[] matrices;
        private readonly SdfVector[] centers;
        private readonly double ballRadius;
    }

    // SdfMirrorRepeat Definition: the copies of the child that the reflections in the walls of the cells of a grid make of it.
    // Cells are the width of the period about the origin, the copy in a neighbouring cell is the mirror image, and so on without
    // end. The point is folded into the cell at the origin, and the child is asked at the images of the folded point (+- itself
    // moved by the whole periods and by the odd half ones) whose box is within the period of the point; a cap at the period keeps
    // the value a bound for the copies that were not asked.
    public sealed class SdfMirrorRepeat : SdfNode
    {
        private const int MaximumImages = 24;

        public SdfMirrorRepeat(SdfNode child, SdfVector period)
        {
            this.child = child;
            this.period = new double[] { Math.Max(period.x, 0), Math.Max(period.y, 0), Math.Max(period.z, 0) };
            fast = SdfCompiledNode.Compile(child);
            bool repeated = this.period[0] > 0 || this.period[1] > 0 || this.period[2] > 0;
            bool boxed = child.Bounds(out boxLower, out boxUpper, out grows);
            if (repeated && !boxed)
            {
                throw new ArgumentException("the shape needs a box to be repeated by reflection");
            }
            reach = new double[3];
            cap = double.PositiveInfinity;
            for (int axis = 0; axis < 3; ++axis)
            {
                if (this.period[axis] > 0)
                {
                    // With a field that is at least the distance to its box outside it, the copies whose box is farther than a period
                    // are left out and the value is capped at a period; any other field needs a wider look and has no cap
                    reach[axis] = grows ? this.period[axis] : 2 * this.period[axis];
                    double count = ((SdfWarpMath.Component(boxUpper, axis) - SdfWarpMath.Component(boxLower, axis)) + 2 * reach[axis]) / this.period[axis];
                    if (count + 2 > MaximumImages)
                    {
                        throw new ArgumentException("the period is too small for the shape (it would look at more than " + MaximumImages + " copies along an axis)");
                    }
                    if (grows)
                    {
                        cap = Math.Min(cap, reach[axis]);
                    }
                }
            }
        }

        private double Fold(double value, double length)
        {
            double t = value + 0.5 * length;
            double w = t - 2 * length * Math.Floor(t / (2 * length));
            return (w <= length ? w : 2 * length - w) - 0.5 * length;
        }

        // The points of an axis that the child is asked at: the folded coordinate moved by 2 m P, and its reflection moved by (2 m + 1) P
        private int Candidates(int axis, double q, Span<double> points)
        {
            double length = period[axis];
            if (length <= 0)
            {
                points[0] = q;
                return 1;
            }
            double lower = SdfWarpMath.Component(boxLower, axis) - reach[axis], upper = SdfWarpMath.Component(boxUpper, axis) + reach[axis];
            int n = 0;
            int first = (int)Math.Ceiling((lower - q) / (2 * length)), last = (int)Math.Floor((upper - q) / (2 * length));
            for (int m = first; m <= last && n < points.Length; ++m)
            {
                points[n++] = q + 2 * m * length;
            }
            first = (int)Math.Ceiling(((lower + q) / length - 1) / 2);
            last = (int)Math.Floor(((upper + q) / length - 1) / 2);
            for (int m = first; m <= last && n < points.Length; ++m)
            {
                points[n++] = -q + (2 * m + 1) * length;
            }
            return n;
        }

        private double Gap(int axis, double u)
        {
            return Math.Max(Math.Max(SdfWarpMath.Component(boxLower, axis) - u, u - SdfWarpMath.Component(boxUpper, axis)), 0);
        }

        public override double Evaluate(SdfVector p)
        {
            double qx = period[0] > 0 ? Fold(p.x, period[0]) : p.x;
            double qy = period[1] > 0 ? Fold(p.y, period[1]) : p.y;
            double qz = period[2] > 0 ? Fold(p.z, period[2]) : p.z;
            Span<double> xs = stackalloc double[2 * MaximumImages], ys = stackalloc double[2 * MaximumImages], zs = stackalloc double[2 * MaximumImages];
            int nx = Candidates(0, qx, xs), ny = Candidates(1, qy, ys), nz = Candidates(2, qz, zs);
            if (nx == 0 || ny == 0 || nz == 0)
            {
                return cap;
            }
            // The copy whose box is nearest first, then the others that can be nearer
            int bx = 0, by = 0, bz = 0;
            for (int i = 1; i < nx; ++i)
            {
                bx = Gap(0, xs[i]) < Gap(0, xs[bx]) ? i : bx;
            }
            for (int i = 1; i < ny; ++i)
            {
                by = Gap(1, ys[i]) < Gap(1, ys[by]) ? i : by;
            }
            for (int i = 1; i < nz; ++i)
            {
                bz = Gap(2, zs[i]) < Gap(2, zs[bz]) ? i : bz;
            }
            double best = fast.Evaluate(new SdfVector(xs[bx], ys[by], zs[bz]));
            for (int i = 0; i < nx; ++i)
            {
                double gx = grows ? Gap(0, xs[i]) : 0;
                for (int j = 0; j < ny; ++j)
                {
                    double gy = grows ? Gap(1, ys[j]) : 0;
                    for (int k = 0; k < nz; ++k)
                    {
                        if (i == bx && j == by && k == bz)
                        {
                            continue;
                        }
                        double gz = grows ? Gap(2, zs[k]) : 0;
                        if (grows && gx * gx + gy * gy + gz * gz >= best * best && best > 0)
                        {
                            continue;
                        }
                        best = Math.Min(best, fast.Evaluate(new SdfVector(xs[i], ys[j], zs[k])));
                    }
                }
            }
            return Math.Min(best, cap);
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
            child.Weights(new SdfVector(period[0] > 0 ? Fold(p.x, period[0]) : p.x, period[1] > 0 ? Fold(p.y, period[1]) : p.y,
                                        period[2] > 0 ? Fold(p.z, period[2]) : p.z), w, weight);
        }

        private readonly SdfNode child, fast;
        private readonly double[] period, reach;
        private readonly SdfVector boxLower, boxUpper;
        private readonly bool grows;
        private readonly double cap;
    }

    // SdfLattice Definition: nx ny nz copies of a child, the copy i, j, k moved by i A + j B + k C. A point is turned into the
    // coordinates of the lattice (u = L^-1 p, for the matrix L of the columns A, B, C), the cell nearest to it along each axis is
    // found (and kept inside the counts), and the copies within a window of cells about it are looked at, nearest first. The
    // window is wide enough that every copy outside it is at least half the narrowest spacing of the planes of the lattice
    // away from the box of the child; the value is capped there.
    public sealed class SdfLattice : SdfNode
    {
        private const int MaximumCellsWithoutBox = 4096;

        public SdfLattice(SdfNode child, int nx, int ny, int nz, SdfVector a, SdfVector b, SdfVector c)
        {
            if (nx < 1 || ny < 1 || nz < 1)
            {
                throw new ArgumentException("the counts must be at least 1");
            }
            this.child = child;
            counts = new int[] { nx, ny, nz };
            fast = SdfCompiledNode.Compile(child);
            SdfVector[] columns = { a, b, c };
            // An axis of one copy has no use for its vector: it gets one across the others, so that the lattice has an inverse
            for (int axis = 0; axis < 3; ++axis)
            {
                if (counts[axis] == 1)
                {
                    columns[axis] = new SdfVector(0, 0, 0);
                }
            }
            for (int axis = 0; axis < 3; ++axis)
            {
                if (counts[axis] > 1)
                {
                    continue;
                }
                SdfVector best = new SdfVector(0, 0, 0);
                double bestLength = -1;
                for (int e = 0; e < 3; ++e)
                {
                    SdfVector candidate = new SdfVector(e == 0 ? 1 : 0, e == 1 ? 1 : 0, e == 2 ? 1 : 0);
                    for (int other = 0; other < 3; ++other)
                    {
                        double length = columns[other].Length();
                        if (other != axis && length > 0)
                        {
                            candidate = candidate - columns[other] * (SdfVector.Dot(candidate, columns[other]) / (length * length));
                        }
                    }
                    if (candidate.Length() > bestLength)
                    {
                        bestLength = candidate.Length();
                        best = candidate;
                    }
                }
                columns[axis] = best.Normalized();
            }
            double[] lattice = { columns[0].x, columns[1].x, columns[2].x, columns[0].y, columns[1].y, columns[2].y, columns[0].z, columns[1].z, columns[2].z };
            if (!(Math.Abs(SdfWarpMath.Determinant(lattice)) > 1e-9))
            {
                throw new ArgumentException("the vectors of the lattice do not span space");
            }
            this.columns = columns;
            inverse = SdfWarpMath.Invert(lattice);
            spacing = new double[3];
            for (int axis = 0; axis < 3; ++axis)
            {
                spacing[axis] = 1 / Math.Sqrt(inverse[3 * axis] * inverse[3 * axis] + inverse[3 * axis + 1] * inverse[3 * axis + 1] + inverse[3 * axis + 2] * inverse[3 * axis + 2]);
            }
            prunable = SdfWarpMath.BallOf(child, out ballCenter, out ballRadius);
            window = new int[3];
            cap = double.PositiveInfinity;
            double narrowest = double.PositiveInfinity;
            for (int axis = 0; axis < 3; ++axis)
            {
                if (counts[axis] > 1)
                {
                    narrowest = Math.Min(narrowest, spacing[axis]);
                }
            }
            double margin = 0.5 * narrowest;
            SdfVector ballFraction = SdfWarpMath.Apply(inverse, ballCenter);
            long cells = (long)nx * ny * nz;
            for (int axis = 0; axis < 3; ++axis)
            {
                if (counts[axis] == 1)
                {
                    window[axis] = 0;
                    continue;
                }
                if (!prunable)
                {
                    window[axis] = counts[axis] - 1;
                    continue;
                }
                double offset = Math.Abs(SdfWarpMath.Component(ballFraction, axis));
                int needed = (int)Math.Ceiling((margin + ballRadius) / spacing[axis] - 0.5 + offset);
                window[axis] = Math.Min(counts[axis] - 1, Math.Max(1, needed));
                if (window[axis] < counts[axis] - 1)
                {
                    cap = Math.Min(cap, (window[axis] + 0.5 - offset) * spacing[axis] - ballRadius);
                }
            }
            if (!prunable && cells > MaximumCellsWithoutBox)
            {
                throw new ArgumentException("a shape without a box that is exact outside it can be repeated in at most " + MaximumCellsWithoutBox + " cells");
            }
        }

        private SdfVector Cell(int i, int j, int k)
        {
            return columns[0] * i + columns[1] * j + columns[2] * k;
        }

        public override double Evaluate(SdfVector p)
        {
            SdfVector u = SdfWarpMath.Apply(inverse, p);
            Span<int> first = stackalloc int[3], last = stackalloc int[3], middle = stackalloc int[3];
            for (int axis = 0; axis < 3; ++axis)
            {
                int index = (int)Math.Round(SdfWarpMath.Component(u, axis));
                middle[axis] = Math.Min(Math.Max(index, 0), counts[axis] - 1);
                first[axis] = Math.Max(0, middle[axis] - window[axis]);
                last[axis] = Math.Min(counts[axis] - 1, middle[axis] + window[axis]);
            }
            double best = fast.Evaluate(p - Cell(middle[0], middle[1], middle[2]));
            for (int i = first[0]; i <= last[0]; ++i)
            {
                for (int j = first[1]; j <= last[1]; ++j)
                {
                    for (int k = first[2]; k <= last[2]; ++k)
                    {
                        if (i == middle[0] && j == middle[1] && k == middle[2])
                        {
                            continue;
                        }
                        SdfVector cell = Cell(i, j, k);
                        if (prunable && (p - cell - ballCenter).Length() - ballRadius >= best && best > 0)
                        {
                            continue;
                        }
                        best = Math.Min(best, fast.Evaluate(p - cell));
                    }
                }
            }
            return Math.Min(best, cap);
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
            SdfVector u = SdfWarpMath.Apply(inverse, p);
            int[] nearest = new int[3];
            for (int axis = 0; axis < 3; ++axis)
            {
                nearest[axis] = Math.Min(Math.Max((int)Math.Round(SdfWarpMath.Component(u, axis)), 0), counts[axis] - 1);
            }
            child.Weights(p - Cell(nearest[0], nearest[1], nearest[2]), w, weight);
        }

        // The box of the copies at the corners of the lattice holds all the others
        public override bool Bounds(out SdfVector lower, out SdfVector upper, out bool grows)
        {
            if (!child.Bounds(out SdfVector childLower, out SdfVector childUpper, out grows))
            {
                return SdfExtent.None(out lower, out upper, out grows);
            }
            double minX = double.PositiveInfinity, minY = double.PositiveInfinity, minZ = double.PositiveInfinity;
            double maxX = double.NegativeInfinity, maxY = double.NegativeInfinity, maxZ = double.NegativeInfinity;
            for (int corner = 0; corner < 8; ++corner)
            {
                SdfVector shift = Cell((corner & 1) != 0 ? counts[0] - 1 : 0, (corner & 2) != 0 ? counts[1] - 1 : 0, (corner & 4) != 0 ? counts[2] - 1 : 0);
                minX = Math.Min(minX, childLower.x + shift.x); minY = Math.Min(minY, childLower.y + shift.y); minZ = Math.Min(minZ, childLower.z + shift.z);
                maxX = Math.Max(maxX, childUpper.x + shift.x); maxY = Math.Max(maxY, childUpper.y + shift.y); maxZ = Math.Max(maxZ, childUpper.z + shift.z);
            }
            lower = new SdfVector(minX, minY, minZ);
            upper = new SdfVector(maxX, maxY, maxZ);
            return true;
        }

        private readonly SdfNode child, fast;
        private readonly int[] counts, window;
        private readonly SdfVector[] columns;
        private readonly double[] inverse, spacing;
        private readonly SdfVector ballCenter;
        private readonly bool prunable;
        private readonly double ballRadius, cap;
    }

}
