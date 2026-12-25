// (not in pbrt-v4) The drift field of the glow discharge of Sivaram, Ramamoorthi and Li (SIGGRAPH 2025), section 5.3: the active
// region is the union of capsules of a fixed radius around quadratic Bezier curves, and the drift velocity at a point is given
// by the curve that is nearest to it, with its tangent T(t) ("laminar": mu = f T) or the direction to it ("extruding": mu is
// directed to the curve, as the inflow of the boundary condition needs; its size is f r / R, so that it vanishes on the
// curve), f(t, theta) being a modulator of the curve parameter t and of the angle theta around the curve.
//
// The densities of the electrons and of the positive and negative ions are then those of the paper: its equations 14 along
// the integral curves of the drift (x' = mu), from densities of one where the curve enters the active region (the backward
// trace to the boundary of its algorithm 1, then the forward integration of the densities). The paper evaluates this at
// every point of every ray on a GPU. Here the drift (mu, its divergence, the distance to the boundary) and the source
// ||mu|| E are tabulated on a regular grid of the box of the active region once, when the medium is made, and the medium
// interpolates the source trilinearly: one lookup per collision. It is the same model, discretised in space; the estimator
// of the radiance that uses it is exact. The paper's two iteration counts are `maxSteps` (the backward trace, N1: a curve
// that has not left the region by then is cut where it is, as in the paper) and the size of the steps (half a cell of the
// grid, its AdaptiveRatio).
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace pbrt
{
    public sealed class BezierDriftField
    {
        private struct Vector
        {
            public double x, y, z;

            public Vector(double x, double y, double z)
            {
                this.x = x;
                this.y = y;
                this.z = z;
            }

            public static Vector operator +(Vector a, Vector b)
            {
                return new Vector(a.x + b.x, a.y + b.y, a.z + b.z);
            }

            public static Vector operator -(Vector a, Vector b)
            {
                return new Vector(a.x - b.x, a.y - b.y, a.z - b.z);
            }

            public static Vector operator *(double s, Vector a)
            {
                return new Vector(s * a.x, s * a.y, s * a.z);
            }

            public static double Dot(Vector a, Vector b)
            {
                return a.x * b.x + a.y * b.y + a.z * b.z;
            }

            public static Vector Cross(Vector a, Vector b)
            {
                return new Vector(a.y * b.z - a.z * b.y, a.z * b.x - a.x * b.z, a.x * b.y - a.y * b.x);
            }

            public double Length()
            {
                return Math.Sqrt(x * x + y * y + z * z);
            }
        }

        // The nearest curve to a point: its parameter, the point on it and the distance
        private struct Location
        {
            public int curve;
            public double t, distance;
            public Vector point;
        }

        public bool laminar = true;
        public double ionization = 100, recombination = 1e-8, attachment = 0.25, ionScale = 10;
        // f(t, theta) = speed exp(-decay s) (1 + modulation cos(lobes theta + phase)), s the length along the curve; the laminar
        // flow is also (1 - (r/R)^2)^falloff across the curve
        public double speed = 1, decay = 0, falloff = 1, modulation = 0, lobes = 2, phase = 0;
        public int maxSteps = 1024, maxResolution = 0;
        // The radius, as a share of the radius of the tube, inside which the source of the extruding flow is held at its value at
        // that radius (the source of the paper's extruding flow goes as 1/r on the axis); 0 is the paper's own
        public double axisCore = 0;
        public double radius;

        // Set by Build()
        public double totalLength, largest, cell;
        public double volume, unionVolume;

        // `controlPoints`: three to each quadratic Bezier curve, or four to each cubic one (`cubic`). A quadratic curve is kept as
        // the cubic that is the same curve.
        public BezierDriftField(List<Point3f> controlPoints, double radius, bool cubic = false)
        {
            this.radius = radius;
            int per = cubic ? 4 : 3;
            int count = controlPoints.Count / per;
            curves = new Vector[count * 4];
            arc = new double[count];
            Vector low = new Vector(double.MaxValue, double.MaxValue, double.MaxValue);
            Vector high = new Vector(-double.MaxValue, -double.MaxValue, -double.MaxValue);
            for (int i = 0; i < count; ++i)
            {
                Vector[] given = new Vector[per];
                for (int k = 0; k < per; ++k)
                {
                    Point3f p = controlPoints[per * i + k];
                    given[k] = new Vector(p.x, p.y, p.z);
                }
                if (cubic)
                {
                    for (int k = 0; k < 4; ++k)
                    {
                        curves[4 * i + k] = given[k];
                    }
                }
                else
                {
                    // (degree elevation: the control points of the same curve as a cubic)
                    curves[4 * i] = given[0];
                    curves[4 * i + 1] = given[0] + (2.0 / 3.0) * (given[1] - given[0]);
                    curves[4 * i + 2] = given[2] + (2.0 / 3.0) * (given[1] - given[2]);
                    curves[4 * i + 3] = given[2];
                }
                // (the box of the control points holds the curve)
                for (int k = 0; k < 4; ++k)
                {
                    Vector v = curves[4 * i + k];
                    low = new Vector(Math.Min(low.x, v.x), Math.Min(low.y, v.y), Math.Min(low.z, v.z));
                    high = new Vector(Math.Max(high.x, v.x), Math.Max(high.y, v.y), Math.Max(high.z, v.z));
                }
                // (the length of the curve: its polyline of 64 segments)
                Vector previous = curves[4 * i];
                for (int step = 1; step <= 64; ++step)
                {
                    Vector next = Evaluate(i, step / 64.0);
                    arc[i] += (next - previous).Length();
                    previous = next;
                }
                totalLength += arc[i];
            }
            boundsLow = low - new Vector(radius, radius, radius);
            boundsHigh = high + new Vector(radius, radius, radius);
        }

        public Bounds3f Bounds()
        {
            Float margin = (Float)(0.001 * radius);
            return new Bounds3f(new Point3f((Float)(boundsLow.x - margin), (Float)(boundsLow.y - margin), (Float)(boundsLow.z - margin)),
                                new Point3f((Float)(boundsHigh.x + margin), (Float)(boundsHigh.y + margin), (Float)(boundsHigh.z + margin)));
        }

        private Vector Evaluate(int curve, double t)
        {
            double u = 1 - t;
            return (u * u * u) * curves[4 * curve] + (3 * u * u * t) * curves[4 * curve + 1] + (3 * u * t * t) * curves[4 * curve + 2] +
                   (t * t * t) * curves[4 * curve + 3];
        }

        private Vector Derivative(int curve, double t)
        {
            double u = 1 - t;
            return (3 * u * u) * (curves[4 * curve + 1] - curves[4 * curve]) + (6 * u * t) * (curves[4 * curve + 2] - curves[4 * curve + 1]) +
                   (3 * t * t) * (curves[4 * curve + 3] - curves[4 * curve + 2]);
        }

        private Vector SecondDerivative(int curve, double t)
        {
            return (6 * (1 - t)) * (curves[4 * curve + 2] - (2.0 * curves[4 * curve + 1]) + curves[4 * curve]) +
                   (6 * t) * (curves[4 * curve + 3] - (2.0 * curves[4 * curve + 2]) + curves[4 * curve + 1]);
        }

        // The point of a curve that is nearest to x: the best of twelve samples, refined by Newton's method on (B - x) . B'
        private void Nearest(int curve, Vector x, out double t, out double distance)
        {
            const int Samples = 16;
            double bestT = 0, best = double.MaxValue;
            for (int i = 0; i <= Samples; ++i)
            {
                double s = (double)i / Samples;
                Vector d = Evaluate(curve, s) - x;
                double squared = Vector.Dot(d, d);
                if (squared < best)
                {
                    best = squared;
                    bestT = s;
                }
            }
            for (int iteration = 0; iteration < 6; ++iteration)
            {
                Vector offset = Evaluate(curve, bestT) - x;
                Vector tangent = Derivative(curve, bestT);
                double slope = Vector.Dot(tangent, tangent) + Vector.Dot(offset, SecondDerivative(curve, bestT));
                if (!(Math.Abs(slope) > 1e-300))
                {
                    break;
                }
                double next = Math.Min(1.0, Math.Max(0.0, bestT - Vector.Dot(offset, tangent) / slope));
                Vector d = Evaluate(curve, next) - x;
                double squared = Vector.Dot(d, d);
                if (squared > best)
                {
                    break;
                }
                best = squared;
                bestT = next;
            }
            t = bestT;
            distance = Math.Sqrt(best);
        }

        private int[] Candidates(Vector x)
        {
            int cx = Math.Min(locateResolution[0] - 1, Math.Max(0, (int)((x.x - locateLow.x) / locateCell)));
            int cy = Math.Min(locateResolution[1] - 1, Math.Max(0, (int)((x.y - locateLow.y) / locateCell)));
            int cz = Math.Min(locateResolution[2] - 1, Math.Max(0, (int)((x.z - locateLow.z) / locateCell)));
            return locateCandidates[cx + locateResolution[0] * (cy + locateResolution[1] * cz)];
        }

        private bool Locate(Vector x, out Location location)
        {
            location = new Location();
            location.distance = double.MaxValue;
            int[] near = Candidates(x);
            if (near == null)
            {
                return false;
            }
            foreach (int curve in near)
            {
                double t, distance;
                Nearest(curve, x, out t, out distance);
                if (distance < location.distance)
                {
                    location.curve = curve;
                    location.t = t;
                    location.distance = distance;
                }
            }
            location.point = Evaluate(location.curve, location.t);
            return true;
        }

        // The drift of one curve at a point whose nearest point on it is `location`
        private Vector CurveVelocity(Vector x, Location location)
        {
            Vector tangent = Derivative(location.curve, location.t);
            double tangentLength = tangent.Length();
            if (!(tangentLength > 0))
            {
                return new Vector(0, 0, 0);
            }
            tangent = (1 / tangentLength) * tangent;
            Vector offset = x - location.point;
            // (the angle around the curve, from a frame that is fixed by the tangent)
            Vector reference = Math.Abs(tangent.y) < 0.9 ? new Vector(0, 1, 0) : new Vector(1, 0, 0);
            Vector u = Vector.Cross(tangent, reference);
            u = (1 / u.Length()) * u;
            Vector v = Vector.Cross(tangent, u);
            double theta = Math.Atan2(Vector.Dot(offset, v), Vector.Dot(offset, u));
            double f = speed * Math.Exp(-decay * location.t * arc[location.curve]) * (1 + modulation * Math.Cos(lobes * theta + phase));
            if (laminar)
            {
                double ratio = location.distance / radius;
                double across = falloff == 0 ? 1 : Math.Pow(Math.Max(0.0, 1 - ratio * ratio), falloff);
                return (f * across) * tangent;
            }
            return (-f / radius) * offset;
        }

        // The drift at a point, which `extension` beyond the wall is still given (the grid needs it near the boundary). Where
        // the capsules of several curves meet, the drifts of the curves are blended by how much farther each is than the
        // nearest (weights that fall off over a quarter of the radius), so that the drift is continuous: a jump of the drift
        // at the surface between two curves would be a source or a sink of the flow (its divergence), where the paper takes the
        // drift to be a potential flow.
        private Vector Velocity(Vector x, double extension)
        {
            int[] near = Candidates(x);
            if (near == null)
            {
                return new Vector(0, 0, 0);
            }
            Location[] found = new Location[near.Length];
            double nearest = double.MaxValue;
            for (int i = 0; i < near.Length; ++i)
            {
                found[i].curve = near[i];
                Nearest(near[i], x, out found[i].t, out found[i].distance);
                found[i].point = Evaluate(near[i], found[i].t);
                nearest = Math.Min(nearest, found[i].distance);
            }
            if (nearest >= radius + extension)
            {
                return new Vector(0, 0, 0);
            }
            double width = 0.25 * radius;
            double total = 0;
            Vector sum = new Vector(0, 0, 0);
            for (int i = 0; i < near.Length; ++i)
            {
                double weight = Math.Exp(-(found[i].distance - nearest) / width) - Math.Exp(-4.6);
                if (weight <= 0 || found[i].distance >= radius + extension)
                {
                    continue;
                }
                total += weight;
                sum = sum + weight * CurveVelocity(x, found[i]);
            }
            return (1 / total) * sum;
        }

        // The grid: the nodes, their drift, its divergence, the distance to the wall and the source
        private int NodeIndex(int i, int j, int k)
        {
            return i + res[0] * (j + res[1] * k);
        }

        public void Build()
        {
            Vector extent = boundsHigh - boundsLow;
            double longest = Math.Max(extent.x, Math.Max(extent.y, extent.z));
            // (`maxResolution` 0: automatic, a cell of a quarter of the radius, but no more than 256 nodes on the longest side)
            cell = Math.Max(radius / 4, longest / ((maxResolution > 0 ? maxResolution : 256) - 8));
            // (the cells in which curves may be near: a curve is a candidate of a cell if it comes within the wall of its middle
            // plus the size of the cell)
            locateCell = Math.Max(2 * radius, longest / 64);
            locateLow = boundsLow;
            locateResolution = new int[3];
            locateResolution[0] = Math.Clamp((int)Math.Ceiling(extent.x / locateCell), 1, 64);
            locateResolution[1] = Math.Clamp((int)Math.Ceiling(extent.y / locateCell), 1, 64);
            locateResolution[2] = Math.Clamp((int)Math.Ceiling(extent.z / locateCell), 1, 64);
            locateCell = Math.Max(locateCell, Math.Max(extent.x / locateResolution[0], Math.Max(extent.y / locateResolution[1], extent.z / locateResolution[2])));
            locateCandidates = new int[locateResolution[0] * locateResolution[1] * locateResolution[2]][];
            List<int> near = new List<int>();
            for (int k = 0; k < locateResolution[2]; ++k)
            {
                for (int j = 0; j < locateResolution[1]; ++j)
                {
                    for (int i = 0; i < locateResolution[0]; ++i)
                    {
                        Vector middle = locateLow + new Vector((i + 0.5) * locateCell, (j + 0.5) * locateCell, (k + 0.5) * locateCell);
                        double reach = 0.5 * Math.Sqrt(3.0) * locateCell;
                        near.Clear();
                        for (int c = 0; c < arc.Length; ++c)
                        {
                            double t, distance;
                            Nearest(c, middle, out t, out distance);
                            if (distance - reach < radius + 3 * cell)
                            {
                                near.Add(c);
                            }
                        }
                        locateCandidates[i + locateResolution[0] * (j + locateResolution[1] * k)] = near.Count > 0 ? near.ToArray() : null;
                    }
                }
            }

            double margin = 3 * cell;
            origin = boundsLow - new Vector(margin, margin, margin);
            res = new int[3];
            res[0] = (int)Math.Ceiling((extent.x + 2 * margin) / cell) + 1;
            res[1] = (int)Math.Ceiling((extent.y + 2 * margin) / cell) + 1;
            res[2] = (int)Math.Ceiling((extent.z + 2 * margin) / cell) + 1;
            int nodes = res[0] * res[1] * res[2];
            flowX = new float[nodes];
            flowY = new float[nodes];
            flowZ = new float[nodes];
            divergence = new float[nodes];
            wallDistance = new float[nodes];
            sourceGrid = new float[nodes];

            // The drift, and the signed distance to the wall (the grid is far from it wherever no curve is near)
            Parallel.For(0, res[2], delegate (int k)
            {
                for (int j = 0; j < res[1]; ++j)
                {
                    for (int i = 0; i < res[0]; ++i)
                    {
                        Vector x = origin + new Vector(i * cell, j * cell, k * cell);
                        Location location;
                        int index = NodeIndex(i, j, k);
                        if (!Locate(x, out location))
                        {
                            wallDistance[index] = (float)(4 * cell);
                            continue;
                        }
                        wallDistance[index] = (float)Math.Min(location.distance - radius, 4 * cell);
                        Vector v = Velocity(x, 2 * cell);
                        flowX[index] = (float)v.x;
                        flowY[index] = (float)v.y;
                        flowZ[index] = (float)v.z;
                    }
                }
            });
            Parallel.For(1, res[2] - 1, delegate (int k)
            {
                for (int j = 1; j < res[1] - 1; ++j)
                {
                    for (int i = 1; i < res[0] - 1; ++i)
                    {
                        divergence[NodeIndex(i, j, k)] = (float)(
                            (flowX[NodeIndex(i + 1, j, k)] - flowX[NodeIndex(i - 1, j, k)]) / (2 * cell) +
                            (flowY[NodeIndex(i, j + 1, k)] - flowY[NodeIndex(i, j - 1, k)]) / (2 * cell) +
                            (flowZ[NodeIndex(i, j, k + 1)] - flowZ[NodeIndex(i, j, k - 1)]) / (2 * cell));
                    }
                }
            });

            // The source at the nodes in the active region and within a cell of it
            double[] partialLargest = new double[res[2]];
            double[] partialVolume = new double[res[2]];
            double[] partialUnion = new double[res[2]];
            Parallel.For(0, res[2], delegate (int k)
            {
                for (int j = 0; j < res[1]; ++j)
                {
                    for (int i = 0; i < res[0]; ++i)
                    {
                        int index = NodeIndex(i, j, k);
                        if (!(wallDistance[index] < cell))
                        {
                            continue;
                        }
                        Vector x = origin + new Vector(i * cell, j * cell, k * cell);
                        double value = Source(x);
                        sourceGrid[index] = (float)value;
                        partialLargest[k] = Math.Max(partialLargest[k], value);
                        // (the share of the cell of the node that is inside the wall, from its distance to it)
                        double inside = Math.Min(1.0, Math.Max(0.0, 0.5 - wallDistance[index] / cell));
                        partialVolume[k] += value * inside * cell * cell * cell;
                        partialUnion[k] += inside * cell * cell * cell;
                    }
                }
            });
            largest = 0;
            volume = 0;
            unionVolume = 0;
            for (int k = 0; k < res[2]; ++k)
            {
                unionVolume += partialUnion[k];
                largest = Math.Max(largest, partialLargest[k]);
                volume += partialVolume[k];
            }
        }

        // The right-hand sides of the paper's equations 14 for the log densities along x' = mu
        private void Rates(Vector x, double e, double p, double n, out Vector velocity, out double de, out double dp, out double dn)
        {
            double div, signedDistance;
            Interpolate(x, out velocity, out div, out signedDistance);
            double size = velocity.Length();
            e = Math.Min(e, 700.0);
            p = Math.Min(p, 700.0);
            n = Math.Min(n, 700.0);
            de = (ionization - attachment) * size - recombination * Math.Exp(p) - div;
            dp = ionization / ionScale * size * Math.Exp(Math.Min(e - p, 700.0)) - recombination / ionScale * (Math.Exp(e) + Math.Exp(n)) - div;
            dn = attachment / ionScale * size * Math.Exp(Math.Min(e - n, 700.0)) - recombination / ionScale * Math.Exp(p) - div;
        }

        // The source ||mu|| E at a point: the backward trace to where the integral curve enters the active region (algorithm 1,
        // TraceBackwards), then the integration of the densities forward from there (IntegrateDensities), in steps of half a cell
        private double Source(Vector x)
        {
            if (axisCore > 0 && !laminar)
            {
                // (inside the core the source is that at its edge, in the direction of the point from the axis)
                Location axis;
                if (Locate(x, out axis) && axis.distance < axisCore * radius)
                {
                    Vector away = x - axis.point;
                    double awayLength = away.Length();
                    Vector tangent = Derivative(axis.curve, axis.t);
                    Vector reference = Math.Abs(tangent.y) < 0.9 * tangent.Length() ? new Vector(0, 1, 0) : new Vector(1, 0, 0);
                    Vector direction = awayLength > 1e-9 * radius ? (1 / awayLength) * away : Vector.Cross(tangent, reference);
                    direction = (1 / direction.Length()) * direction;
                    x = axis.point + (axisCore * radius) * direction;
                }
            }
            Vector velocity;
            double div, signedDistance;
            Interpolate(x, out velocity, out div, out signedDistance);
            double here = velocity.Length();
            if (!(here > 1e-12 * speed))
            {
                return 0;
            }
            Vector p = x;
            double tau = 0;
            for (int step = 0; step < maxSteps; ++step)
            {
                Interpolate(p, out velocity, out div, out signedDistance);
                if (signedDistance >= 0)
                {
                    break;
                }
                double size = velocity.Length();
                if (!(size > 1e-12 * speed))
                {
                    break;
                }
                double h = 0.5 * cell / size;
                Vector next = BackwardStep(p, h);
                Vector ignoredVelocity;
                double ignoredDivergence, nextDistance;
                Interpolate(next, out ignoredVelocity, out ignoredDivergence, out nextDistance);
                if (nextDistance >= 0)
                {
                    // (it left the region within this step: shorten the step to the boundary)
                    h *= signedDistance / (signedDistance - nextDistance);
                    next = BackwardStep(p, h);
                    tau += h;
                    p = next;
                    break;
                }
                tau += h;
                p = next;
            }

            // Forward: the log densities start at zero (the densities at one) where the curve enters
            double e = 0, pp = 0, n = 0;
            double time = 0;
            for (int step = 0; step < 100000 && time < tau; ++step)
            {
                Vector v1, v2, v3, v4;
                double e1, p1, n1, e2, p2, n2, e3, p3, n3, e4, p4, n4;
                Rates(p, e, pp, n, out v1, out e1, out p1, out n1);
                // (half a cell of the path, and no more than a tenth of change of a log density in a step: the densities
                // can be stiff where the drift is slow, and a step of the path alone would be unstable there)
                double size = Math.Max(v1.Length(), 1e-12 * speed);
                double change = Math.Max(Math.Abs(e1), Math.Max(Math.Abs(p1), Math.Abs(n1)));
                double h = Math.Min(Math.Min(tau - time, 0.5 * cell / size), 0.1 / Math.Max(change, 1e-300));
                Rates(p + (0.5 * h) * v1, e + 0.5 * h * e1, pp + 0.5 * h * p1, n + 0.5 * h * n1, out v2, out e2, out p2, out n2);
                Rates(p + (0.5 * h) * v2, e + 0.5 * h * e2, pp + 0.5 * h * p2, n + 0.5 * h * n2, out v3, out e3, out p3, out n3);
                Rates(p + h * v3, e + h * e3, pp + h * p3, n + h * n3, out v4, out e4, out p4, out n4);
                p = p + (h / 6) * (v1 + (2.0 * v2) + (2.0 * v3) + v4);
                e += h / 6 * (e1 + 2 * e2 + 2 * e3 + e4);
                pp += h / 6 * (p1 + 2 * p2 + 2 * p3 + p4);
                n += h / 6 * (n1 + 2 * n2 + 2 * n3 + n4);
                time += h;
            }
            return here * Math.Exp(Math.Min(e, 700.0));
        }

        private Vector BackwardStep(Vector p, double h)
        {
            Vector v1, v2, v3, v4;
            double div, signedDistance;
            Interpolate(p, out v1, out div, out signedDistance);
            Interpolate(p - (0.5 * h) * v1, out v2, out div, out signedDistance);
            Interpolate(p - (0.5 * h) * v2, out v3, out div, out signedDistance);
            Interpolate(p - h * v3, out v4, out div, out signedDistance);
            return p - (h / 6) * (v1 + (2.0 * v2) + (2.0 * v3) + v4);
        }

        // Trilinear interpolation of the drift, its divergence and the distance to the wall
        private void Interpolate(Vector x, out Vector velocity, out double div, out double signedDistance)
        {
            double fx = (x.x - origin.x) / cell, fy = (x.y - origin.y) / cell, fz = (x.z - origin.z) / cell;
            int i = Math.Min(res[0] - 2, Math.Max(0, (int)Math.Floor(fx)));
            int j = Math.Min(res[1] - 2, Math.Max(0, (int)Math.Floor(fy)));
            int k = Math.Min(res[2] - 2, Math.Max(0, (int)Math.Floor(fz)));
            double tx = Math.Min(1.0, Math.Max(0.0, fx - i)), ty = Math.Min(1.0, Math.Max(0.0, fy - j)), tz = Math.Min(1.0, Math.Max(0.0, fz - k));
            double vx = 0, vy = 0, vz = 0, d = 0, s = 0;
            for (int c = 0; c < 8; ++c)
            {
                int di = c & 1, dj = (c >> 1) & 1, dk = (c >> 2) & 1;
                double w = (di == 1 ? tx : 1 - tx) * (dj == 1 ? ty : 1 - ty) * (dk == 1 ? tz : 1 - tz);
                int index = NodeIndex(i + di, j + dj, k + dk);
                vx += w * flowX[index];
                vy += w * flowY[index];
                vz += w * flowZ[index];
                d += w * divergence[index];
                s += w * wallDistance[index];
            }
            velocity = new Vector(vx, vy, vz);
            div = d;
            signedDistance = s;
        }

        // The source of the emission at a point of the space of the medium (zero outside the active region)
        public double SourceAt(Point3f point)
        {
            Vector x = new Vector(point.x, point.y, point.z);
            double fx = (x.x - origin.x) / cell, fy = (x.y - origin.y) / cell, fz = (x.z - origin.z) / cell;
            if (fx < 0 || fy < 0 || fz < 0 || fx > res[0] - 1 || fy > res[1] - 1 || fz > res[2] - 1)
            {
                return 0;
            }
            Vector velocity;
            double div, signedDistance;
            Interpolate(x, out velocity, out div, out signedDistance);
            if (signedDistance >= 0)
            {
                return 0;
            }
            int i = Math.Min(res[0] - 2, (int)Math.Floor(fx)), j = Math.Min(res[1] - 2, (int)Math.Floor(fy)), k = Math.Min(res[2] - 2, (int)Math.Floor(fz));
            double tx = fx - i, ty = fy - j, tz = fz - k;
            double value = 0;
            for (int c = 0; c < 8; ++c)
            {
                int di = c & 1, dj = (c >> 1) & 1, dk = (c >> 2) & 1;
                double w = (di == 1 ? tx : 1 - tx) * (dj == 1 ? ty : 1 - ty) * (dk == 1 ? tz : 1 - tz);
                value += w * sourceGrid[NodeIndex(i + di, j + dj, k + dk)];
            }
            return value;
        }

        // The speed of the drift at a point (for the temperature that goes with it)
        public double SpeedAt(Point3f point)
        {
            Vector velocity;
            double div, signedDistance;
            Interpolate(new Vector(point.x, point.y, point.z), out velocity, out div, out signedDistance);
            return velocity.Length();
        }

        // Whether a box of the space of the medium may hold gas, and the largest source at the nodes within it
        public bool Reaches(Point3f low, Point3f high, out double most)
        {
            most = 0;
            int i0 = Math.Max(0, (int)Math.Floor((low.x - origin.x) / cell)), i1 = Math.Min(res[0] - 1, (int)Math.Ceiling((high.x - origin.x) / cell));
            int j0 = Math.Max(0, (int)Math.Floor((low.y - origin.y) / cell)), j1 = Math.Min(res[1] - 1, (int)Math.Ceiling((high.y - origin.y) / cell));
            int k0 = Math.Max(0, (int)Math.Floor((low.z - origin.z) / cell)), k1 = Math.Min(res[2] - 1, (int)Math.Ceiling((high.z - origin.z) / cell));
            bool reaches = false;
            for (int k = k0; k <= k1; ++k)
            {
                for (int j = j0; j <= j1; ++j)
                {
                    for (int i = i0; i <= i1; ++i)
                    {
                        int index = NodeIndex(i, j, k);
                        if (wallDistance[index] < cell)
                        {
                            reaches = true;
                            most = Math.Max(most, sourceGrid[index]);
                        }
                    }
                }
            }
            return reaches;
        }

        private readonly Vector[] curves;
        private readonly double[] arc;
        private Vector boundsLow, boundsHigh, origin, locateLow;
        private double locateCell;
        private int[] res, locateResolution;
        private int[][] locateCandidates;
        private float[] flowX, flowY, flowZ, divergence, wallDistance, sourceGrid;
    }
}
