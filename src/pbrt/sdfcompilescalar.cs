// (not in pbrt-v4) sdfcompilescalar.cs
//
// A value of a compiled field that is written like a number: SdfScalar holds an expression of the compiler and the operators
// +, -, * and / and the functions below make the expressions (each result is stored in a variable, so that a value that is used
// twice is computed once). The compiled form of a shape can then follow its Evaluate line by line.

using System;
using System.Linq.Expressions;

namespace pbrt
{

    // SdfCondition Definition: a comparison, or several joined by &
    public readonly struct SdfCondition
    {
        public SdfCondition(Expression expression)
        {
            this.expression = expression;
        }

        public static SdfCondition operator &(SdfCondition a, SdfCondition b)
        {
            return new SdfCondition(Expression.AndAlso(a.expression, b.expression));
        }

        public static SdfCondition operator ^(SdfCondition a, SdfCondition b)
        {
            return new SdfCondition(Expression.ExclusiveOr(a.expression, b.expression));
        }

        public static SdfCondition operator !(SdfCondition a)
        {
            return new SdfCondition(Expression.Not(a.expression));
        }

        public static SdfCondition operator |(SdfCondition a, SdfCondition b)
        {
            return new SdfCondition(Expression.OrElse(a.expression, b.expression));
        }

        public readonly Expression expression;
    }

    // SdfScalar Definition
    public readonly struct SdfScalar
    {
        public SdfScalar(SdfCompileContext context, Expression expression)
        {
            this.context = context;
            this.expression = expression;
        }

        public static SdfScalar Of(SdfCompileContext context, double value)
        {
            return new SdfScalar(context, context.Constant(value));
        }

        private SdfScalar Make(Expression value)
        {
            return new SdfScalar(context, context.Define(value));
        }

        private SdfScalar Lift(double value)
        {
            return Of(context, value);
        }

        public static SdfScalar operator +(SdfScalar a, SdfScalar b)
        {
            return a.Make(a.context.Add(a.expression, b.expression));
        }

        public static SdfScalar operator +(SdfScalar a, double b)
        {
            return a + a.Lift(b);
        }

        public static SdfScalar operator +(double a, SdfScalar b)
        {
            return b.Lift(a) + b;
        }

        public static SdfScalar operator -(SdfScalar a, SdfScalar b)
        {
            return a.Make(a.context.Subtract(a.expression, b.expression));
        }

        public static SdfScalar operator -(SdfScalar a, double b)
        {
            return a - a.Lift(b);
        }

        public static SdfScalar operator -(double a, SdfScalar b)
        {
            return b.Lift(a) - b;
        }

        public static SdfScalar operator -(SdfScalar a)
        {
            return a.Make(a.context.Negate(a.expression));
        }

        public static SdfScalar operator *(SdfScalar a, SdfScalar b)
        {
            return a.Make(a.context.Multiply(a.expression, b.expression));
        }

        public static SdfScalar operator *(SdfScalar a, double b)
        {
            return a * a.Lift(b);
        }

        public static SdfScalar operator *(double a, SdfScalar b)
        {
            return b.Lift(a) * b;
        }

        public static SdfScalar operator /(SdfScalar a, SdfScalar b)
        {
            return a.Make(a.context.Divide(a.expression, b.expression));
        }

        public static SdfScalar operator /(SdfScalar a, double b)
        {
            return a / a.Lift(b);
        }

        public static SdfScalar operator /(double a, SdfScalar b)
        {
            return b.Lift(a) / b;
        }

        public SdfScalar Sqrt()
        {
            return Make(context.Sqrt(expression));
        }

        public SdfScalar Abs()
        {
            return Make(context.Abs(expression));
        }

        public SdfScalar Log()
        {
            return Make(context.Log(expression));
        }

        public SdfScalar Sin()
        {
            return Make(context.Sin(expression));
        }

        public SdfScalar Cos()
        {
            return Make(context.Cos(expression));
        }

        public bool IsValid
        {
            get { return context != null; }
        }

        public SdfScalar Acos()
        {
            return Make(context.Acos(expression));
        }

        public SdfScalar Cbrt()
        {
            return Make(context.Cbrt(expression));
        }

        public static SdfScalar Atan2(SdfScalar y, SdfScalar x)
        {
            return y.Make(y.context.Atan2(y.expression, x.expression));
        }

        public SdfScalar Floor()
        {
            return Make(context.Floor(expression));
        }

        public SdfScalar Min(SdfScalar other)
        {
            return Make(context.Min(expression, other.expression));
        }

        public SdfScalar Min(double other)
        {
            return Min(Lift(other));
        }

        public SdfScalar Max(SdfScalar other)
        {
            return Make(context.Max(expression, other.expression));
        }

        public SdfScalar Max(double other)
        {
            return Max(Lift(other));
        }

        public SdfScalar Clamp(double lower, double upper)
        {
            return Max(lower).Min(upper);
        }

        public SdfScalar Pow(double exponent)
        {
            return Make(context.Pow(expression, context.Constant(exponent)));
        }

        public SdfScalar Square()
        {
            return this * this;
        }

        // a < b ? ifTrue : ifFalse, and the same for the other comparisons (both values are worked out: they are numbers, which
        // do not fail)
        public static SdfScalar IfLess(SdfScalar a, SdfScalar b, SdfScalar ifTrue, SdfScalar ifFalse)
        {
            return a.Make(Expression.Condition(Expression.LessThan(a.expression, b.expression), ifTrue.expression, ifFalse.expression));
        }

        public static SdfScalar IfLessOrEqual(SdfScalar a, SdfScalar b, SdfScalar ifTrue, SdfScalar ifFalse)
        {
            return a.Make(Expression.Condition(Expression.LessThanOrEqual(a.expression, b.expression), ifTrue.expression, ifFalse.expression));
        }

        public static SdfScalar IfGreater(SdfScalar a, SdfScalar b, SdfScalar ifTrue, SdfScalar ifFalse)
        {
            return a.Make(Expression.Condition(Expression.GreaterThan(a.expression, b.expression), ifTrue.expression, ifFalse.expression));
        }

        public static SdfScalar IfGreaterOrEqual(SdfScalar a, SdfScalar b, SdfScalar ifTrue, SdfScalar ifFalse)
        {
            return a.Make(Expression.Condition(Expression.GreaterThanOrEqual(a.expression, b.expression), ifTrue.expression, ifFalse.expression));
        }

        public SdfCondition Lt(SdfScalar other)
        {
            return new SdfCondition(Expression.LessThan(expression, other.expression));
        }

        public SdfCondition Le(SdfScalar other)
        {
            return new SdfCondition(Expression.LessThanOrEqual(expression, other.expression));
        }

        public SdfCondition Gt(SdfScalar other)
        {
            return new SdfCondition(Expression.GreaterThan(expression, other.expression));
        }

        public SdfCondition Ge(SdfScalar other)
        {
            return new SdfCondition(Expression.GreaterThanOrEqual(expression, other.expression));
        }

        public SdfCondition Lt(double other)
        {
            return Lt(Lift(other));
        }

        public SdfCondition Le(double other)
        {
            return Le(Lift(other));
        }

        public SdfCondition Gt(double other)
        {
            return Gt(Lift(other));
        }

        public SdfCondition Ge(double other)
        {
            return Ge(Lift(other));
        }

        // condition ? ifTrue : ifFalse
        public static SdfScalar Select(SdfCondition condition, SdfScalar ifTrue, SdfScalar ifFalse)
        {
            return ifTrue.Make(Expression.Condition(condition.expression, ifTrue.expression, ifFalse.expression));
        }

        public static SdfScalar Select(SdfCondition condition, double ifTrue, SdfScalar ifFalse)
        {
            return Select(condition, Of(ifFalse.context, ifTrue), ifFalse);
        }

        public static SdfScalar Select(SdfCondition condition, SdfScalar ifTrue, double ifFalse)
        {
            return Select(condition, ifTrue, Of(ifTrue.context, ifFalse));
        }

        // 1 where the value is above 0 and -1 elsewhere, as (value > 0 ? 1 : -1)
        public SdfScalar SignOrMinusOne()
        {
            return IfGreater(this, Lift(0), Lift(1), Lift(-1));
        }

        public readonly SdfCompileContext context;
        public readonly Expression expression;
    }

    // SdfCompiledMath Definition: the pieces that several compiled shapes share
    public static class SdfCompiledMath
    {
        public static SdfScalar Scalar(SdfCompileContext context, Expression expression)
        {
            return new SdfScalar(context, expression);
        }

        // The length of (x, y, z) in the norm of the given power, as SdfNorm.Length
        public static SdfScalar NormLength(SdfScalar x, SdfScalar y, SdfScalar z, double power)
        {
            if (power == 2)
            {
                return (x * x + y * y + z * z).Sqrt();
            }
            return (x.Abs().Pow(power) + y.Abs().Pow(power) + z.Abs().Pow(power)).Pow(1 / power);
        }

        public static SdfScalar NormLength(SdfScalar x, SdfScalar y, double power)
        {
            if (power == 2)
            {
                return (x * x + y * y).Sqrt();
            }
            return (x.Abs().Pow(power) + y.Abs().Pow(power)).Pow(1 / power);
        }

        // The distance to the box with the half sizes (hx, hy) in the plane, as SdfOutline.Box
        public static SdfScalar OutlineBox(SdfScalar px, SdfScalar py, double hx, double hy)
        {
            SdfScalar dx = px.Abs() - hx, dy = py.Abs() - hy;
            SdfScalar ox = dx.Max(0), oy = dy.Max(0);
            return (ox * ox + oy * oy).Sqrt() + dx.Max(dy).Min(0);
        }

        // The distance from p to the triangle a b c, as SdfTriangle.Distance: the closest point by the regions of its corners, edges
        // and face, chosen in the same order
        public static SdfScalar TriangleDistance(SdfScalar px, SdfScalar py, SdfScalar pz, SdfVector a, SdfVector b, SdfVector c)
        {
            SdfVector ab = b - a, ac = c - a;
            SdfScalar apx = px - a.x, apy = py - a.y, apz = pz - a.z;
            SdfScalar d1 = apx * ab.x + apy * ab.y + apz * ab.z, d2 = apx * ac.x + apy * ac.y + apz * ac.z;
            SdfScalar r0 = (apx * apx + apy * apy + apz * apz).Sqrt();
            SdfScalar bpx = px - b.x, bpy = py - b.y, bpz = pz - b.z;
            SdfScalar d3 = bpx * ab.x + bpy * ab.y + bpz * ab.z, d4 = bpx * ac.x + bpy * ac.y + bpz * ac.z;
            SdfScalar r1 = (bpx * bpx + bpy * bpy + bpz * bpz).Sqrt();
            SdfScalar vc = d1 * d4 - d3 * d2;
            SdfScalar t2 = d1 / (d1 - d3);
            SdfScalar e2x = apx - t2 * ab.x, e2y = apy - t2 * ab.y, e2z = apz - t2 * ab.z;
            SdfScalar r2 = (e2x * e2x + e2y * e2y + e2z * e2z).Sqrt();
            SdfScalar cpx = px - c.x, cpy = py - c.y, cpz = pz - c.z;
            SdfScalar d5 = cpx * ab.x + cpy * ab.y + cpz * ab.z, d6 = cpx * ac.x + cpy * ac.y + cpz * ac.z;
            SdfScalar r3 = (cpx * cpx + cpy * cpy + cpz * cpz).Sqrt();
            SdfScalar vb = d5 * d2 - d1 * d6;
            SdfScalar t4 = d2 / (d2 - d6);
            SdfScalar e4x = apx - t4 * ac.x, e4y = apy - t4 * ac.y, e4z = apz - t4 * ac.z;
            SdfScalar r4 = (e4x * e4x + e4y * e4y + e4z * e4z).Sqrt();
            SdfScalar va = d3 * d6 - d5 * d4;
            SdfScalar w = (d4 - d3) / ((d4 - d3) + (d5 - d6));
            SdfScalar e5x = bpx - (c.x - b.x) * w, e5y = bpy - (c.y - b.y) * w, e5z = bpz - (c.z - b.z) * w;
            SdfScalar r5 = (e5x * e5x + e5y * e5y + e5z * e5z).Sqrt();
            SdfScalar denominator = 1 / (va + vb + vc);
            SdfScalar v = vb * denominator, u = vc * denominator;
            SdfScalar e6x = apx - ab.x * v - ac.x * u, e6y = apy - ab.y * v - ac.y * u, e6z = apz - ab.z * v - ac.z * u;
            SdfScalar r6 = (e6x * e6x + e6y * e6y + e6z * e6z).Sqrt();
            SdfScalar result = r6;
            result = SdfScalar.Select(va.Le(0) & (d4 - d3).Ge(0) & (d5 - d6).Ge(0), r5, result);
            result = SdfScalar.Select(vb.Le(0) & d2.Ge(0) & d6.Le(0), r4, result);
            result = SdfScalar.Select(d6.Ge(0) & d5.Le(d6), r3, result);
            result = SdfScalar.Select(vc.Le(0) & d1.Ge(0) & d3.Le(0), r2, result);
            result = SdfScalar.Select(d3.Ge(0) & d4.Le(d3), r1, result);
            result = SdfScalar.Select(d1.Le(0) & d2.Le(0), r0, result);
            return result;
        }
    }

}
