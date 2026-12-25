// (not in pbrt-v4) sdfmetashapes.cs
//
// Metashapes: a field that other fields are children of. The children are shapes of any kind (any SdfNode); the field adds up a
// kernel of the distance to each of them, the way metaballs add up a kernel of the distance to the center of each ball
// (Blinn 1982, Wyvill, McPheeters and Wyvill 1986). Each child i of strength s_i gives
//
//     s_i (1 - (max(d_i, 0) / R)^2)^3   for d_i < R,   0 for d_i >= R,
//
// where d_i is the value of the child and R the falloff, and the surface is where the sum is the threshold. A ball of radius r is
// the child sphere(r) with the falloff R; metaballs(...) of sdfops.cs is that case with the distance to the center in place of the
// distance to the surface. The kernel has the slope 0 at the surface of a child and inside it, so the blobs of neighboring shapes
// join with a continuous slope, and the sum stays at the strength inside a child.
//
// The value of the field is a distance bound, like the value of every field of the system: the difference of the threshold and the
// sum, divided by the largest slope that the sum can have (a bound for the children that are 1-Lipschitz), which no step of a ray
// crosses the surface with. Away from the shapes that bound would be flat, so there the value is the distance to the nearest child
// less how far from a child the surface can be, which is also a lower bound of the distance to the surface (the surface is
// within `reach` of some child, since a sum of at least the threshold needs a kernel of at least the share of the threshold in the
// total strength).
//
// The field is not an exact distance, and a single child of strength 1 under a threshold below 1 is the child offset outward by
// reach: use offset(a, -d) (or a threshold of 1, where the blobs do not join) to keep a shape at its size.

using System;
using System.Linq.Expressions;

namespace pbrt
{

    // SdfMetaShapes Definition
    public sealed class SdfMetaShapes : SdfNode
    {
        // The largest slope of the kernel (1 - s^2)^3 as a function of s: 6 s (1 - s^2)^2 at s = 1 / sqrt(5), 96 / (25 sqrt(5))
        private const double KernelSlope = 1.7175;

        // SdfMetaShapes Public Methods
        public SdfMetaShapes(double threshold, double falloff, SdfNode[] children, double[] strengths)
        {
            if (children.Length == 0 || children.Length != strengths.Length)
            {
                throw new ArgumentException("it takes at least one shape, and a strength for each");
            }
            if (!(threshold > 0))
            {
                throw new ArgumentException("the threshold must be above 0");
            }
            if (!(falloff > 0))
            {
                throw new ArgumentException("the falloff must be above 0");
            }
            this.threshold = threshold;
            this.falloff = falloff;
            this.children = (SdfNode[])children.Clone();
            this.strengths = (double[])strengths.Clone();
            double total = 0, slope = 0;
            for (int i = 0; i < children.Length; ++i)
            {
                if (!(strengths[i] > 0))
                {
                    throw new ArgumentException("a strength must be above 0");
                }
                total += strengths[i];
                slope += strengths[i] * KernelSlope * children[i].Lipschitz() / falloff;
            }
            inverseSlope = 1 / Math.Max(slope, 1e-12);
            inverseFalloff = 1 / falloff;
            // A point of the surface has a kernel of at least threshold / total strength, so it is within reach of some child
            double share = threshold / total;
            reach = share >= 1 ? 0 : falloff * Math.Sqrt(1 - Math.Pow(share, 1.0 / 3.0));
        }

        public override double Evaluate(SdfVector p)
        {
            double sum = 0, nearest = double.PositiveInfinity;
            for (int i = 0; i < children.Length; ++i)
            {
                double distance = children[i].Evaluate(p);
                nearest = Math.Min(nearest, distance);
                if (distance < falloff)
                {
                    double s = Math.Max(distance, 0) * inverseFalloff;
                    double kernel = Math.Max(1 - s * s, 0);
                    sum += strengths[i] * kernel * kernel * kernel;
                }
            }
            double blob = (threshold - sum) * inverseSlope;
            return blob > 0 ? Math.Max(blob, nearest - reach) : blob;
        }

        public override Expression Compile(SdfCompileContext context, Expression x, Expression y, Expression z)
        {
            Expression sum = context.Constant(0);
            Expression nearest = null;
            Expression zero = context.Constant(0), one = context.Constant(1);
            for (int i = 0; i < children.Length; ++i)
            {
                Expression distance = context.Compile(children[i], x, y, z);
                nearest = nearest == null ? distance : context.Min(nearest, distance);
                Expression s = context.Multiply(context.Max(distance, zero), context.Constant(inverseFalloff));
                Expression kernel = context.Max(context.Subtract(one, context.Multiply(s, s)), zero);
                Expression cube = context.Multiply(context.Multiply(kernel, kernel), kernel);
                sum = context.Add(sum, context.Multiply(context.Constant(strengths[i]), cube));
            }
            Expression blob = context.Define(context.Multiply(context.Subtract(context.Constant(threshold), sum), context.Constant(inverseSlope)));
            Expression far = context.Subtract(nearest, context.Constant(reach));
            return Expression.Condition(Expression.GreaterThan(blob, zero), context.Max(blob, far), blob);
        }

        public override SdfVector AnalyticGradient(SdfVector p, double h)
        {
            double sum = 0, nearest = double.PositiveInfinity;
            int nearestChild = 0;
            double[] distances = new double[children.Length];
            for (int i = 0; i < children.Length; ++i)
            {
                distances[i] = children[i].Evaluate(p);
                if (distances[i] < nearest)
                {
                    nearest = distances[i];
                    nearestChild = i;
                }
                if (distances[i] < falloff)
                {
                    double s = Math.Max(distances[i], 0) * inverseFalloff;
                    double kernel = Math.Max(1 - s * s, 0);
                    sum += strengths[i] * kernel * kernel * kernel;
                }
            }
            double blob = (threshold - sum) * inverseSlope;
            if (blob > 0 && nearest - reach > blob)
            {
                return children[nearestChild].AnalyticGradient(p, h);
            }
            SdfVector gradient = new SdfVector(0, 0, 0);
            for (int i = 0; i < children.Length; ++i)
            {
                if (distances[i] > 0 && distances[i] < falloff)
                {
                    double s = distances[i] * inverseFalloff;
                    double slope = 6 * s * (1 - s * s) * (1 - s * s) * inverseFalloff;
                    // The value falls where the sum rises
                    gradient += children[i].AnalyticGradient(p, h) * (strengths[i] * slope * inverseSlope);
                }
            }
            return gradient;
        }

        // The box of the children, and the reach beyond them that the surface can have
        public override bool Bounds(out SdfVector lower, out SdfVector upper, out bool grows)
        {
            double minX = double.PositiveInfinity, minY = double.PositiveInfinity, minZ = double.PositiveInfinity;
            double maxX = double.NegativeInfinity, maxY = double.NegativeInfinity, maxZ = double.NegativeInfinity;
            for (int i = 0; i < children.Length; ++i)
            {
                if (!children[i].Bounds(out SdfVector childLower, out SdfVector childUpper, out bool childGrows))
                {
                    return SdfExtent.None(out lower, out upper, out grows);
                }
                minX = Math.Min(minX, childLower.x); minY = Math.Min(minY, childLower.y); minZ = Math.Min(minZ, childLower.z);
                maxX = Math.Max(maxX, childUpper.x); maxY = Math.Max(maxY, childUpper.y); maxZ = Math.Max(maxZ, childUpper.z);
            }
            lower = new SdfVector(minX, minY, minZ);
            upper = new SdfVector(maxX, maxY, maxZ);
            SdfExtent.Expand(ref lower, ref upper, reach);
            grows = false;
            return true;
        }

        public override bool IsRigorous()
        {
            for (int i = 0; i < children.Length; ++i)
            {
                if (!children[i].IsRigorous())
                {
                    return false;
                }
            }
            return true;
        }

        public override int NodeCount()
        {
            int count = 1;
            for (int i = 0; i < children.Length; ++i)
            {
                count += children[i].NodeCount();
            }
            return count;
        }

        // The share of a labelled child in the material at p is its share in the sum of the kernels
        public override void Weights(SdfVector p, SdfWeights w, double weight)
        {
            double[] contributions = new double[children.Length];
            double sum = 0, nearest = double.PositiveInfinity;
            int nearestChild = 0;
            for (int i = 0; i < children.Length; ++i)
            {
                double distance = children[i].Evaluate(p);
                if (distance < nearest)
                {
                    nearest = distance;
                    nearestChild = i;
                }
                if (distance < falloff)
                {
                    double s = Math.Max(distance, 0) * inverseFalloff;
                    double kernel = Math.Max(1 - s * s, 0);
                    contributions[i] = strengths[i] * kernel * kernel * kernel;
                    sum += contributions[i];
                }
            }
            if (sum <= 0)
            {
                children[nearestChild].Weights(p, w, weight);
                return;
            }
            for (int i = 0; i < children.Length; ++i)
            {
                if (contributions[i] > 0)
                {
                    children[i].Weights(p, w, weight * contributions[i] / sum);
                }
            }
        }

        private readonly double threshold, falloff, inverseFalloff, inverseSlope, reach;
        private readonly SdfNode[] children;
        private readonly double[] strengths;
    }

}
