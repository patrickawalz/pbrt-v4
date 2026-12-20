// (not in pbrt-v4) sdflod.cs
//
// The acceleration nodes of Hubert-Brierre, Guerin, Peytavie and Galin, "Accelerating Signed Distance Functions" (Eurographics 2025 / CGF),
// as nodes of the construction tree (SdfNode):
//
//   SdfConservativeProxy   (section 4.1, the proxy node P) the field f outside a convex volume V is replaced by b(p) = d(p, V) + eps, where
//                          eps = min of f over the boundary of V. It is a conservative field (|b| <= |f|), exactly 1-Lipschitz outside V and not
//                          continuous at the boundary of V, so it is only placed below nodes that read the field by its sign (union, intersection,
//                          difference, transformations). The same node with V inside the solid replaces f inside V by -(d(p, boundary of V) + eps),
//                          eps the least depth of the boundary of V.
//   SdfLipschitzProxy      (section 4.2, the proxy node C) the continuous 1-Lipschitz proxy: with v = d(p, V), alpha = s(v / dr) and
//                              f/lambda                                 in V,
//                              ((1 - alpha) f + alpha v) / lambda       in V + B(dr) - V,
//                              (v - dr) + dr / lambda                   beyond,
//                          lambda = 1 + lambda_s sup|f - v| / dr, with sup|f - v| <= 2 r + dr (r the radius of V about its centre, the solid in V).
//   SdfLevelOfDetail       (section 5.1) the continuous level of detail node: the interpolation of a high and a low resolution field
//                              ((1 - alpha) h + alpha l) / lambda,
//                          alpha(p) = 0 up to the distance r of the viewer e, 1 from r + dr, linear between; lambda = max(Lipschitz h, Lipschitz l)
//                          + sup|h - l| / dr, where for exact distances sup|h - l| is the Hausdorff distance of the two surfaces.
//   SdfNormalWarp          (section 5.2) the normal warping: the value is that of the simplified field f~, and the normal is that of the detailed
//                          field f at the projection of p onto the surface of f~ (`steps` steps of p - f~(p) n, n the gradient of f~; 0 steps: the
//                          gradient of f at p), the geometric normal where the warped one points into the surface (n . w < 0, figure 19).
//
// The volumes V are a sphere and a box. Where the paper takes eps (and the radius for lambda) from a priori knowledge of the field, they are
// given or, by default, found by sampling the boundary of V and subtracting the Lipschitz bound of the field times the covering radius of the samples.

using System;
using System.Linq.Expressions;

namespace pbrt
{
    // The convex volume of a proxy: the distance to it, its depth inside, a box, and points on its boundary
    public abstract class SdfConvexVolume
    {
        // The distance from p to the volume (0 inside)
        public abstract double Distance(SdfVector p);

        // The distance from a point inside to the boundary (0 outside)
        public abstract double Depth(SdfVector p);

        public abstract bool Contains(SdfVector p);

        // The radius of the sphere about Center that holds the volume
        public abstract double Radius();

        public abstract SdfVector Center();

        public abstract void Box(out SdfVector lower, out SdfVector upper);

        // About `count` points of the boundary, and a radius within which every point of the boundary has one of them
        public abstract SdfVector[] BoundaryPoints(int count, out double covering);

        // The distance from the point to the volume (0 inside) as a compiled expression
        public abstract Expression CompileDistance(SdfCompileContext context, Expression x, Expression y, Expression z);
    }

    public sealed class SdfSphereVolume : SdfConvexVolume
    {
        public SdfSphereVolume(SdfVector center, double radius)
        {
            this.center = center;
            this.radius = radius;
        }

        public override double Distance(SdfVector p)
        {
            return Math.Max((p - center).Length() - radius, 0);
        }

        public override Expression CompileDistance(SdfCompileContext context, Expression x, Expression y, Expression z)
        {
            Expression dx = context.Subtract(x, context.Constant(center.x));
            Expression dy = context.Subtract(y, context.Constant(center.y));
            Expression dz = context.Subtract(z, context.Constant(center.z));
            Expression squared = context.Add(context.Add(context.Multiply(dx, dx), context.Multiply(dy, dy)), context.Multiply(dz, dz));
            return context.Define(context.Max(context.Subtract(context.Sqrt(squared), context.Constant(radius)), context.Constant(0)));
        }

        public override double Depth(SdfVector p)
        {
            return Math.Max(radius - (p - center).Length(), 0);
        }

        public override bool Contains(SdfVector p)
        {
            return (p - center).Length() <= radius;
        }

        public override double Radius()
        {
            return radius;
        }

        public override SdfVector Center()
        {
            return center;
        }

        public override void Box(out SdfVector lower, out SdfVector upper)
        {
            lower = center - new SdfVector(radius, radius, radius);
            upper = center + new SdfVector(radius, radius, radius);
        }

        // The Fibonacci lattice of the sphere; no point of the sphere is farther than twice the mean spacing sqrt(4 pi / n) radius from one
        public override SdfVector[] BoundaryPoints(int count, out double covering)
        {
            SdfVector[] points = new SdfVector[count];
            double golden = Math.PI * (3 - Math.Sqrt(5));
            for (int i = 0; i < count; ++i)
            {
                double z = 1 - 2 * (i + 0.5) / count;
                double r = Math.Sqrt(Math.Max(0, 1 - z * z));
                double phi = golden * i;
                points[i] = center + radius * new SdfVector(r * Math.Cos(phi), r * Math.Sin(phi), z);
            }
            covering = 2 * radius * Math.Sqrt(4 * Math.PI / count);
            return points;
        }

        private SdfVector center;
        private double radius;
    }

    public sealed class SdfBoxVolume : SdfConvexVolume
    {
        public SdfBoxVolume(SdfVector lower, SdfVector upper)
        {
            this.lower = lower;
            this.upper = upper;
        }

        public override double Distance(SdfVector p)
        {
            return SdfExtent.Distance(p, lower, upper);
        }

        public override Expression CompileDistance(SdfCompileContext context, Expression x, Expression y, Expression z)
        {
            return context.Define(context.Sqrt(context.BoxDistance(lower, upper, x, y, z)));
        }

        public override double Depth(SdfVector p)
        {
            if (!Contains(p))
            {
                return 0;
            }
            return Math.Min(Math.Min(Math.Min(p.x - lower.x, upper.x - p.x), Math.Min(p.y - lower.y, upper.y - p.y)), Math.Min(p.z - lower.z, upper.z - p.z));
        }

        public override bool Contains(SdfVector p)
        {
            return p.x >= lower.x && p.x <= upper.x && p.y >= lower.y && p.y <= upper.y && p.z >= lower.z && p.z <= upper.z;
        }

        public override double Radius()
        {
            return 0.5 * (upper - lower).Length();
        }

        public override SdfVector Center()
        {
            return 0.5 * (lower + upper);
        }

        public override void Box(out SdfVector lowerBound, out SdfVector upperBound)
        {
            lowerBound = lower;
            upperBound = upper;
        }

        // A grid on each of the six faces; the half diagonal of a cell covers its face
        public override SdfVector[] BoundaryPoints(int count, out double covering)
        {
            int m = Math.Max(2, (int)Math.Ceiling(Math.Sqrt(count / 6.0)));
            SdfVector size = upper - lower;
            SdfVector[] points = new SdfVector[6 * m * m];
            int k = 0;
            double worst = 0;
            for (int face = 0; face < 6; ++face)
            {
                int axis = face / 2;
                bool high = (face & 1) == 1;
                int a = (axis + 1) % 3, b = (axis + 2) % 3;
                double[] s = { size.x, size.y, size.z };
                double[] lo = { lower.x, lower.y, lower.z };
                double cellA = s[a] / m, cellB = s[b] / m;
                worst = Math.Max(worst, 0.5 * Math.Sqrt(cellA * cellA + cellB * cellB));
                for (int i = 0; i < m; ++i)
                {
                    for (int j = 0; j < m; ++j)
                    {
                        double[] c = new double[3];
                        c[axis] = high ? lo[axis] + s[axis] : lo[axis];
                        c[a] = lo[a] + (i + 0.5) * cellA;
                        c[b] = lo[b] + (j + 0.5) * cellB;
                        points[k++] = new SdfVector(c[0], c[1], c[2]);
                    }
                }
            }
            covering = worst;
            return points;
        }

        private SdfVector lower, upper;
    }

    // SdfConservativeProxy Definition (the proxy node P of the paper)
    public sealed class SdfConservativeProxy : SdfNode
    {
        // `epsilon` below 0: found from the boundary of the volume. `inside`: the volume is inside the solid and replaces the field inside it.
        public SdfConservativeProxy(SdfNode child, SdfConvexVolume volume, bool inside, double epsilon)
        {
            this.child = child;
            this.volume = volume;
            this.inside = inside;
            this.epsilon = epsilon >= 0 ? epsilon : Epsilon(child, volume, inside);
            lipschitz = Math.Max(child.Lipschitz(), 1);
        }

        // eps = min f over the boundary of V (inside: min of -f), as a lower bound: the least sample minus the Lipschitz bound times the covering radius
        public static double Epsilon(SdfNode field, SdfConvexVolume volume, bool inside)
        {
            double covering;
            SdfVector[] points = volume.BoundaryPoints(4096, out covering);
            double least = double.MaxValue;
            for (int i = 0; i < points.Length; ++i)
            {
                double v = field.Evaluate(points[i]);
                least = Math.Min(least, inside ? -v : v);
            }
            return Math.Max(0, least - Math.Max(field.Lipschitz(), 1) * covering);
        }

        public double Epsilon()
        {
            return epsilon;
        }

        public override Expression Compile(SdfCompileContext context, Expression x, Expression y, Expression z)
        {
            if (inside)
            {
                return null;
            }
            Expression distance = volume.CompileDistance(context, x, y, z);
            ParameterExpression result = context.Changing(typeof(double));
            Expression near = context.Scoped(() => context.statements.Add(Expression.Assign(result, context.Compile(child, x, y, z))));
            context.statements.Add(Expression.IfThenElse(Expression.GreaterThan(distance, context.Constant(0)),
                                                         Expression.Assign(result, context.Add(distance, context.Constant(epsilon))), near));
            return result;
        }

        public override double Evaluate(SdfVector p)
        {
            if (inside)
            {
                return volume.Contains(p) ? -(volume.Depth(p) + epsilon) : child.Evaluate(p);
            }
            return volume.Contains(p) ? child.Evaluate(p) : volume.Distance(p) + epsilon;
        }

        public override double Lipschitz()
        {
            return lipschitz;
        }

        public override int NodeCount()
        {
            return 1 + child.NodeCount();
        }

        public override SdfNode WithProxies(int threshold, double blend)
        {
            return this;
        }

        // The value jumps at the boundary of the volume, so the bounds that the Lipschitz constant gives about a point do not hold over a ball that
        // meets it: the bounds are those of the field over the part of the ball inside the volume and of the box distance over the rest
        public override SdfNode Prune(SdfVector center, double radius, out double least, out double most)
        {
            double distance = volume.Distance(center);
            if (inside)
            {
                SdfNode prunedInside = child.Prune(center, radius, out least, out most);
                if (distance - radius <= 0)
                {
                    least = Math.Min(least, -(volume.Radius() + epsilon));
                    most = Math.Max(most, -epsilon);
                }
                return new SdfConservativeProxy(prunedInside, volume, true, epsilon);
            }
            if (distance - radius > 0)
            {
                least = distance - radius + epsilon;
                most = distance + radius + epsilon;
                return this;
            }
            SdfNode pruned = child.Prune(center, radius, out least, out most);
            least = Math.Min(least, epsilon);
            most = Math.Max(most, distance + radius + epsilon);
            return new SdfConservativeProxy(pruned, volume, false, epsilon);
        }

        public override SdfVector AnalyticGradient(SdfVector p, double h)
        {
            if (inside ? volume.Contains(p) : !volume.Contains(p))
            {
                return Gradient(p, h);
            }
            return child.AnalyticGradient(p, h);
        }

        public override bool Bounds(out SdfVector lower, out SdfVector upper, out bool grows)
        {
            if (inside)
            {
                return child.Bounds(out lower, out upper, out grows);
            }
            volume.Box(out lower, out upper);
            grows = true;
            return true;
        }

        private SdfNode child;
        private SdfConvexVolume volume;
        private bool inside;
        private double epsilon, lipschitz;
    }

    // SdfLipschitzProxy Definition (the proxy node C of the paper)
    public sealed class SdfLipschitzProxy : SdfNode
    {
        // `smooth`: s is the smoothstep (lambda_s = 1.5), else the identity (lambda_s = 1)
        public SdfLipschitzProxy(SdfNode child, SdfConvexVolume volume, double deltaR, bool smooth)
        {
            this.child = child;
            this.volume = volume;
            this.deltaR = deltaR;
            this.smooth = smooth;
            double lambdaS = smooth ? 1.5 : 1;
            double r = volume.Radius();
            double fieldBound = Math.Max(child.Lipschitz(), 1);
            lambda = fieldBound + lambdaS * (2 * r + deltaR) / deltaR;
        }

        public double Lambda()
        {
            return lambda;
        }

        public override Expression Compile(SdfCompileContext context, Expression x, Expression y, Expression z)
        {
            Expression v = volume.CompileDistance(context, x, y, z);
            ParameterExpression result = context.Changing(typeof(double));
            Expression inverse = context.Constant(1.0 / lambda);
            Expression middle = context.Scoped(() =>
            {
                Expression t = context.Define(context.Multiply(v, context.Constant(1.0 / deltaR)));
                Expression alpha = smooth ? context.Define(context.Multiply(context.Multiply(t, t), context.Subtract(context.Constant(3), context.Multiply(context.Constant(2), t)))) : t;
                Expression f = context.Compile(child, x, y, z);
                Expression blended = context.Add(context.Multiply(context.Subtract(context.Constant(1), alpha), f), context.Multiply(alpha, v));
                context.statements.Add(Expression.Assign(result, context.Multiply(blended, inverse)));
            });
            Expression inside = context.Scoped(() => context.statements.Add(Expression.Assign(result, context.Multiply(context.Compile(child, x, y, z), inverse))));
            Expression far = Expression.Assign(result, context.Add(context.Subtract(v, context.Constant(deltaR)), context.Constant(deltaR / lambda)));
            context.statements.Add(Expression.IfThenElse(Expression.LessThanOrEqual(v, context.Constant(0)), inside,
                                                         Expression.IfThenElse(Expression.GreaterThanOrEqual(v, context.Constant(deltaR)), far, middle)));
            return result;
        }

        public override double Evaluate(SdfVector p)
        {
            double v = volume.Distance(p);
            if (v <= 0)
            {
                return child.Evaluate(p) / lambda;
            }
            if (v >= deltaR)
            {
                return (v - deltaR) + deltaR / lambda;
            }
            double t = v / deltaR;
            double alpha = smooth ? t * t * (3 - 2 * t) : t;
            return ((1 - alpha) * child.Evaluate(p) + alpha * v) / lambda;
        }

        // 1-Lipschitz by construction
        public override double Lipschitz()
        {
            return 1;
        }

        public override int NodeCount()
        {
            return 1 + child.NodeCount();
        }

        public override SdfNode WithProxies(int threshold, double blend)
        {
            return this;
        }

        // The field is continuous, scaled by 1 / lambda inside, so the distance to the surface is lambda times its value there
        public override bool Bounds(out SdfVector lower, out SdfVector upper, out bool grows)
        {
            volume.Box(out lower, out upper);
            grows = true;
            return true;
        }

        private SdfNode child;
        private SdfConvexVolume volume;
        private double deltaR, lambda;
        private bool smooth;
    }

    // SdfLevelOfDetail Definition (the continuous level of detail node)
    public sealed class SdfLevelOfDetail : SdfNode
    {
        // `deviation` below 0: estimated (see Deviation)
        public SdfLevelOfDetail(SdfNode high, SdfNode low, SdfVector viewer, double r, double deltaR, double deviation)
        {
            this.high = high;
            this.low = low;
            this.viewer = viewer;
            this.r = r;
            this.deltaR = deltaR;
            this.deviation = deviation >= 0 ? deviation : Deviation(high, low);
            lambda = Math.Max(1, Math.Max(high.Lipschitz(), low.Lipschitz())) + this.deviation / deltaR;
        }

        // sup |h - l|: for exact distances the Hausdorff distance of the two surfaces. Estimated by sampling the boxes of both, expanded by a quarter,
        // with a safety factor 1.25 (not a proof: "float lodDeviation" gives it where it is known)
        public static double Deviation(SdfNode high, SdfNode low)
        {
            SdfVector lowerA, upperA, lowerB, upperB;
            bool growsA, growsB;
            if (!high.Bounds(out lowerA, out upperA, out growsA) || !low.Bounds(out lowerB, out upperB, out growsB))
            {
                return 1;
            }
            SdfVector lower = new SdfVector(Math.Min(lowerA.x, lowerB.x), Math.Min(lowerA.y, lowerB.y), Math.Min(lowerA.z, lowerB.z));
            SdfVector upper = new SdfVector(Math.Max(upperA.x, upperB.x), Math.Max(upperA.y, upperB.y), Math.Max(upperA.z, upperB.z));
            SdfVector size = upper - lower;
            lower = lower - 0.25 * size;
            upper = upper + 0.25 * size;
            Random random = new Random(12345);
            double worst = 0;
            for (int i = 0; i < 20000; ++i)
            {
                SdfVector p = new SdfVector(lower.x + random.NextDouble() * (upper.x - lower.x), lower.y + random.NextDouble() * (upper.y - lower.y),
                                            lower.z + random.NextDouble() * (upper.z - lower.z));
                worst = Math.Max(worst, Math.Abs(high.Evaluate(p) - low.Evaluate(p)));
            }
            return 1.25 * worst;
        }

        public double Lambda()
        {
            return lambda;
        }

        // 0 up to the distance r of the viewer, 1 from r + dr
        public double Alpha(SdfVector p)
        {
            double d = (p - viewer).Length();
            if (d <= r)
            {
                return 0;
            }
            if (d >= r + deltaR)
            {
                return 1;
            }
            return (d - r) / deltaR;
        }

        public override Expression Compile(SdfCompileContext context, Expression x, Expression y, Expression z)
        {
            Expression dx = context.Subtract(x, context.Constant(viewer.x));
            Expression dy = context.Subtract(y, context.Constant(viewer.y));
            Expression dz = context.Subtract(z, context.Constant(viewer.z));
            Expression distance = context.Define(context.Sqrt(context.Add(context.Add(context.Multiply(dx, dx), context.Multiply(dy, dy)), context.Multiply(dz, dz))));
            ParameterExpression result = context.Changing(typeof(double));
            Expression inverse = context.Constant(1.0 / lambda);
            Expression near = context.Scoped(() => context.statements.Add(Expression.Assign(result, context.Multiply(context.Compile(high, x, y, z), inverse))));
            Expression far = context.Scoped(() => context.statements.Add(Expression.Assign(result, context.Multiply(context.Compile(low, x, y, z), inverse))));
            Expression between = context.Scoped(() =>
            {
                Expression alpha = context.Define(context.Multiply(context.Subtract(distance, context.Constant(r)), context.Constant(1.0 / deltaR)));
                Expression blended = context.Add(context.Multiply(context.Subtract(context.Constant(1), alpha), context.Compile(high, x, y, z)),
                                                 context.Multiply(alpha, context.Compile(low, x, y, z)));
                context.statements.Add(Expression.Assign(result, context.Multiply(blended, inverse)));
            });
            context.statements.Add(Expression.IfThenElse(Expression.LessThanOrEqual(distance, context.Constant(r)), near,
                                                         Expression.IfThenElse(Expression.GreaterThanOrEqual(distance, context.Constant(r + deltaR)), far, between)));
            return result;
        }

        public override double Evaluate(SdfVector p)
        {
            double alpha = Alpha(p);
            if (alpha <= 0)
            {
                return high.Evaluate(p) / lambda;
            }
            if (alpha >= 1)
            {
                return low.Evaluate(p) / lambda;
            }
            return ((1 - alpha) * high.Evaluate(p) + alpha * low.Evaluate(p)) / lambda;
        }

        public override double Lipschitz()
        {
            return 1;
        }

        public override int NodeCount()
        {
            return 1 + high.NodeCount() + low.NodeCount();
        }

        public override SdfNode WithProxies(int threshold, double blend)
        {
            return this;
        }

        public override bool Bounds(out SdfVector lower, out SdfVector upper, out bool grows)
        {
            SdfVector lowerA, upperA, lowerB, upperB;
            bool growsA, growsB;
            if (high.Bounds(out lowerA, out upperA, out growsA) && low.Bounds(out lowerB, out upperB, out growsB))
            {
                lower = new SdfVector(Math.Min(lowerA.x, lowerB.x), Math.Min(lowerA.y, lowerB.y), Math.Min(lowerA.z, lowerB.z));
                upper = new SdfVector(Math.Max(upperA.x, upperB.x), Math.Max(upperA.y, upperB.y), Math.Max(upperA.z, upperB.z));
                grows = false;
                return true;
            }
            return SdfExtent.None(out lower, out upper, out grows);
        }

        private SdfNode high, low;
        private SdfVector viewer;
        private double r, deltaR, deviation, lambda;
    }

    // SdfNormalWarp Definition (the normal warping of section 5.2)
    public sealed class SdfNormalWarp : SdfNode
    {
        public SdfNormalWarp(SdfNode simplified, SdfNode detailed, int steps)
        {
            this.simplified = simplified;
            this.detailed = detailed;
            this.steps = steps;
        }

        public override double Evaluate(SdfVector p)
        {
            return simplified.Evaluate(p);
        }

        public override double Lipschitz()
        {
            return simplified.Lipschitz();
        }

        public override double Lipschitz(SdfVector center, double radius)
        {
            return simplified.Lipschitz(center, radius);
        }

        public override bool HasLocalBounds()
        {
            return simplified.HasLocalBounds();
        }

        public override bool IsRigorous()
        {
            return simplified.IsRigorous();
        }

        public override int NodeCount()
        {
            return simplified.NodeCount() + detailed.NodeCount();
        }

        public override SdfNode WithProxies(int threshold, double blend)
        {
            return this;
        }

        public override bool Bounds(out SdfVector lower, out SdfVector upper, out bool grows)
        {
            return simplified.Bounds(out lower, out upper, out grows);
        }

        public override SdfNode Prune(SdfVector center, double radius, out double least, out double most)
        {
            // (the ray steps use the value of the simplified field only)
            return simplified.Prune(center, radius, out least, out most);
        }

        public override SdfVector AnalyticGradient(SdfVector p, double h)
        {
            return Warped(p, h, true);
        }

        public override SdfVector Gradient(SdfVector p, double h, bool analytic)
        {
            return Warped(p, h, analytic);
        }

        // The geometric gradient of the simplified field, and with it the warped normal: the direction of the gradient of the detailed field at the
        // projection of p onto the surface of the simplified one, with the length of the geometric gradient
        private SdfVector Warped(SdfVector p, double h, bool analytic)
        {
            SdfVector geometric = simplified.Gradient(p, h, analytic);
            double length = geometric.Length();
            if (!(length > 0))
            {
                return geometric;
            }
            SdfVector n = geometric / length;
            SdfVector q = p;
            SdfVector direction = n;
            for (int i = 0; i < steps; ++i)
            {
                q = q - simplified.Evaluate(q) * direction;
                SdfVector g = simplified.Gradient(q, h, analytic);
                double gl = g.Length();
                if (gl > 0)
                {
                    direction = g / gl;
                }
            }
            SdfVector warped = detailed.Gradient(q, h, analytic);
            double warpedLength = warped.Length();
            if (!(warpedLength > 0))
            {
                return geometric;
            }
            warped = warped / warpedLength;
            // a normal that points into the surface is replaced by the geometric one (figure 19)
            if (SdfVector.Dot(warped, n) < 0)
            {
                return geometric;
            }
            return length * warped;
        }

        private SdfNode simplified, detailed;
        private int steps;
    }
}
