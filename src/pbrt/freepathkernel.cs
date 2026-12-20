// (not in pbrt-v4) freepathkernel.cs
//
// Non-exponential media whose transport functions are designed directly as free-flight distributions: Bitterli, Ravichandran, Mueller,
// Wrenninge, Novak, Marschner and Jarosz, "A radiative transfer framework for non-exponential media" (2018), section 4.1 (Table 1) and
// Algorithm 1 of section 5. The medium keeps its coefficients; "string freeflight" gives the distribution pp(tau) of the free flight between
// two scatterers in a medium of unit density, and the other three transport functions follow from it (Figure 4):
//     pf(tau) = 1 - cdf(tau)                (the free flight from a surface to a scatterer)
//     fp(tau) = pf(tau) / mean              (normalised: a scatterer is reached from a surface)
//     ff(tau) = integral of fp from tau on  (a surface is reached from a surface)
// with the mean of pp. A segment between two vertices has the kernel ff (both ends on surfaces), pf (one end a scatterer) or pp (both ends
// scatterers) of the optical depth tau of the segment, which is the integral of the extinction of the medium along it: the kernel of a
// segment is T(tau) of the base kernel with the macroscopic optical depth put in (equation 25). Unlike the scale mixtures of kernelmedium.cs
// (the kernels that are a mean of exponentials), these kernels are not a mean of exponentials in general (a step, a ramp, impulses and the
// Erlang distribution are not), so a segment cannot be a classical segment at a drawn density. Its walk is Algorithm 1: the optical depth
// tau* of the free flight is drawn from fp (the walk leaves a surface) or pp (it leaves a scatterer), the distance s at which the optical
// depth of the ray is tau* is found (analytically in a medium that is the same everywhere, by the integral of the extinction along the
// ray in any other), and the segment ends there if s lies before the next surface, with the weight kernel / (extinction x density of tau*),
// or at the surface, with the weight kernel / probability of tau* beyond it. The collision has the extinction of the medium in its
// density, so what the kernel of a segment is of its optical depth also holds when the extinction varies.
//
//   "string freeflight"  "exponential" (default: the classical medium)
//                        "delta"         pp is a single impulse: "float freeflightmean" (default 1). pf is a step, ff a ramp.
//                        "deltasum"      impulses ("float freeflightimpulses", with "float freeflightweights", equal by default).
//                        "uniform"       pp uniform on ("float freeflightmin" default 0, "float freeflightmax" default 2): pf is a linear ramp.
//                        "linear"        pp = 2/b (1 - x/b) on (0, b): "float freeflightmax" (b, default 3).
//                        "exponentials"  a sum of exponentials: pp = sum w_i exp-density(rate_i): "float freeflightrates", "float freeflightweights".
//                        "erlang"        the Erlang distribution of "integer freeflightshape" (2, the monopole of the paper) and "float freeflightrate"
//                                        (default: the shape, so that the mean is 1; the monopole has 3 (1 - albedo) (1 - g albedo)).
//   "float freeflightquadrature"  (1e-5) The relative tolerance of the optical depth in a medium that is not the same everywhere.
//
// What is exact and what is not. The distribution of the free flight, the kernels and their sampling are closed forms. The optical depth
// is exact in a medium that is the same everywhere. In any other it is the integral of the extinction along the ray, which is done by
// adaptive Gauss-Legendre quadrature over the segments of the majorant of the medium (it is exact for the trilinear density of a grid
// whose majorant cells are its voxels, which is cubic along a ray), refined until the integral has changed by less than the tolerance
// of "freeflightquadrature": the one place where the rendering is not unbiased up to that tolerance (Bitterli et al. say the same of their
// raymarching: "analytically in homogeneous media, or numerically using regular tracking/raymarching in heterogeneous media").
// A distribution with impulses (delta, deltasum) has its scatterer at one optical depth: a path that leaves a scatterer
// has its next scatterer where the optical depth is that of an impulse, which is found in a chromatic medium by the wavelength that samples
// and found again by the others (they have a share only where their optical depth is that of an impulse, which is everywhere in a gray
// medium); the connection of two scatterers (bidirectional) has the kernel pp, an impulse, which a connection finds with probability zero.
// A medium with such a kernel is rendered by the path tracers ("volpath", "integralvolpath"), not by "bdpt"/"integralbdpt" where two
// scatterers are connected.

using System;
using System.Collections.Generic;

namespace pbrt
{
    using static pbrt;

    public enum FreePathDesign
    {
        Delta,
        DeltaSum,
        Uniform,
        Linear,
        Exponentials,
        Erlang
    }

    // FreePathKernel Definition: pp, pf, fp and ff of a medium of unit density
    public sealed class FreePathKernel
    {
        public static FreePathKernel Create(ParameterDictionary parameters, FileLoc loc)
        {
            string name = parameters.GetOneString("freeflight", "exponential");
            if (name == "exponential")
            {
                return null;
            }
            if (parameters.GetOneString("kernel", "exponential") != "exponential")
            {
                ErrorExit(loc, "\"freeflight\" and \"kernel\" both design the transmittance of a medium: use one.");
            }
            FreePathKernel kernel = new FreePathKernel();
            kernel.quadratureTolerance = parameters.GetOneFloat("freeflightquadrature", 1e-5f);
            if (name == "delta")
            {
                kernel.design = FreePathDesign.DeltaSum;
                kernel.positions = new double[] { parameters.GetOneFloat("freeflightmean", 1) };
                kernel.weights = new double[] { 1 };
            }
            else if (name == "deltasum")
            {
                kernel.design = FreePathDesign.DeltaSum;
                List<Float> positions = parameters.GetFloatArray("freeflightimpulses");
                List<Float> weights = parameters.GetFloatArray("freeflightweights");
                if (positions.Count == 0 || (weights.Count != 0 && weights.Count != positions.Count))
                {
                    ErrorExit(loc, "\"freeflight\" \"deltasum\" needs \"freeflightimpulses\" and, if given, as many \"freeflightweights\".");
                }
                kernel.positions = new double[positions.Count];
                kernel.weights = new double[positions.Count];
                double total = 0;
                for (int i = 0; i < positions.Count; ++i)
                {
                    double weight = weights.Count == 0 ? 1 : weights[i];
                    if (!(positions[i] > 0) || !(weight > 0))
                    {
                        ErrorExit(loc, "\"freeflight\" \"deltasum\": the impulses and their weights must be positive.");
                    }
                    kernel.positions[i] = positions[i];
                    kernel.weights[i] = weight;
                    total += weight;
                }
                for (int i = 0; i < kernel.weights.Length; ++i)
                {
                    kernel.weights[i] /= total;
                }
            }
            else if (name == "uniform")
            {
                kernel.design = FreePathDesign.Uniform;
                kernel.low = parameters.GetOneFloat("freeflightmin", 0);
                kernel.high = parameters.GetOneFloat("freeflightmax", 2);
                if (!(kernel.low >= 0) || !(kernel.high > kernel.low))
                {
                    ErrorExit(loc, "\"freeflight\" \"uniform\": needs 0 <= \"freeflightmin\" < \"freeflightmax\".");
                }
            }
            else if (name == "linear")
            {
                kernel.design = FreePathDesign.Linear;
                kernel.high = parameters.GetOneFloat("freeflightmax", 3);
                if (!(kernel.high > 0))
                {
                    ErrorExit(loc, "\"freeflight\" \"linear\": \"freeflightmax\" must be positive.");
                }
            }
            else if (name == "exponentials")
            {
                kernel.design = FreePathDesign.Exponentials;
                List<Float> rates = parameters.GetFloatArray("freeflightrates");
                List<Float> weights = parameters.GetFloatArray("freeflightweights");
                if (rates.Count == 0 || (weights.Count != 0 && weights.Count != rates.Count))
                {
                    ErrorExit(loc, "\"freeflight\" \"exponentials\" needs \"freeflightrates\" and, if given, as many \"freeflightweights\".");
                }
                kernel.rates = new double[rates.Count];
                kernel.weights = new double[rates.Count];
                double total = 0;
                for (int i = 0; i < rates.Count; ++i)
                {
                    double weight = weights.Count == 0 ? 1 : weights[i];
                    if (!(rates[i] > 0) || !(weight > 0))
                    {
                        ErrorExit(loc, "\"freeflight\" \"exponentials\": the rates and their weights must be positive.");
                    }
                    kernel.rates[i] = rates[i];
                    kernel.weights[i] = weight;
                    total += weight;
                }
                for (int i = 0; i < kernel.weights.Length; ++i)
                {
                    kernel.weights[i] /= total;
                }
            }
            else if (name == "erlang")
            {
                kernel.design = FreePathDesign.Erlang;
                kernel.shape = parameters.GetOneInt("freeflightshape", 2);
                if (kernel.shape < 1)
                {
                    ErrorExit(loc, "\"freeflight\" \"erlang\": \"freeflightshape\" must be at least 1.");
                }
                kernel.rate = parameters.GetOneFloat("freeflightrate", kernel.shape);
                if (!(kernel.rate > 0))
                {
                    ErrorExit(loc, "\"freeflight\" \"erlang\": \"freeflightrate\" must be positive.");
                }
            }
            else
            {
                ErrorExit(loc, StringPrintf("\"%s\": unknown \"freeflight\"; expected \"exponential\", \"delta\", \"deltasum\", \"uniform\", \"linear\", \"exponentials\" or \"erlang\".", name));
            }
            kernel.mean = kernel.ComputeMean();
            return kernel;
        }

        // Whether pp has impulses (a scatterer at certain optical depths from the one before it)
        public bool Atomic
        {
            get { return design == FreePathDesign.DeltaSum; }
        }

        public double mean;
        public double quadratureTolerance = 1e-5;

        private double ComputeMean()
        {
            switch (design)
            {
            case FreePathDesign.DeltaSum:
            {
                double sum = 0;
                for (int i = 0; i < positions.Length; ++i)
                {
                    sum += weights[i] * positions[i];
                }
                return sum;
            }
            case FreePathDesign.Uniform:
                return 0.5 * (low + high);
            case FreePathDesign.Linear:
                return high / 3;
            case FreePathDesign.Exponentials:
            {
                double sum = 0;
                for (int i = 0; i < rates.Length; ++i)
                {
                    sum += weights[i] / rates[i];
                }
                return sum;
            }
            default:
                return shape / rate;
            }
        }

        // pp(tau): the density of the free flight between two scatterers (zero for the impulses, which have no density)
        public double Pp(double tau)
        {
            switch (design)
            {
            case FreePathDesign.DeltaSum:
                return 0;
            case FreePathDesign.Uniform:
                return tau >= low && tau <= high ? 1 / (high - low) : 0;
            case FreePathDesign.Linear:
                return tau >= 0 && tau < high ? 2 / high * (1 - tau / high) : 0;
            case FreePathDesign.Exponentials:
            {
                double sum = 0;
                for (int i = 0; i < rates.Length; ++i)
                {
                    sum += weights[i] * rates[i] * Math.Exp(-rates[i] * tau);
                }
                return sum;
            }
            default:
            {
                if (tau < 0)
                {
                    return 0;
                }
                if (tau == 0)
                {
                    return shape == 1 ? rate : 0;
                }
                return Math.Exp(shape * Math.Log(rate) + (shape - 1) * Math.Log(tau) - rate * tau - LogGamma(shape));
            }
            }
        }

        // pf(tau) = 1 - cdf(tau): the probability that a free flight between scatterers is longer than tau
        public double Pf(double tau)
        {
            if (double.IsPositiveInfinity(tau))
            {
                return 0;
            }
            switch (design)
            {
            case FreePathDesign.DeltaSum:
            {
                double sum = 0;
                for (int i = 0; i < positions.Length; ++i)
                {
                    if (positions[i] > tau)
                    {
                        sum += weights[i];
                    }
                }
                return sum;
            }
            case FreePathDesign.Uniform:
                return tau <= low ? 1 : (tau >= high ? 0 : (high - tau) / (high - low));
            case FreePathDesign.Linear:
                return tau >= high ? 0 : (1 - tau / high) * (1 - tau / high);
            case FreePathDesign.Exponentials:
            {
                double sum = 0;
                for (int i = 0; i < rates.Length; ++i)
                {
                    sum += weights[i] * Math.Exp(-rates[i] * tau);
                }
                return sum;
            }
            default:
            {
                double x = rate * tau, term = 1, sum = 1;
                for (int j = 1; j < shape; ++j)
                {
                    term *= x / j;
                    sum += term;
                }
                return Math.Exp(-x) * sum;
            }
            }
        }

        // fp(tau) = pf(tau) / mean: the density of the free flight from a surface to a scatterer
        public double Fp(double tau)
        {
            return Pf(tau) / mean;
        }

        // ff(tau): the probability that the free flight from a surface is longer than tau (the integral of fp from tau on)
        public double Ff(double tau)
        {
            if (double.IsPositiveInfinity(tau))
            {
                return 0;
            }
            switch (design)
            {
            case FreePathDesign.DeltaSum:
            {
                double sum = 0;
                for (int i = 0; i < positions.Length; ++i)
                {
                    sum += weights[i] * Math.Max(0, positions[i] - tau);
                }
                return sum / mean;
            }
            case FreePathDesign.Uniform:
            {
                double excess;
                if (tau <= low)
                {
                    excess = mean - tau;
                }
                else if (tau >= high)
                {
                    excess = 0;
                }
                else
                {
                    excess = (high - tau) * (high - tau) / (2 * (high - low));
                }
                return excess / mean;
            }
            case FreePathDesign.Linear:
            {
                if (tau >= high)
                {
                    return 0;
                }
                double rest = 1 - tau / high;
                return rest * rest * rest;
            }
            case FreePathDesign.Exponentials:
            {
                double sum = 0;
                for (int i = 0; i < rates.Length; ++i)
                {
                    sum += weights[i] / rates[i] * Math.Exp(-rates[i] * tau);
                }
                return sum / mean;
            }
            default:
            {
                double x = rate * tau, term = 1, sum = shape;
                for (int m = 1; m < shape; ++m)
                {
                    term *= x / m;
                    sum += (shape - m) * term;
                }
                return Math.Exp(-x) * sum / shape;
            }
            }
        }

        // The optical depth of the free flight from a scatterer (pp): `atom` is the impulse that was drawn, for the impulses, and -1 otherwise
        public double SamplePp(VolumeServices rs, out int atom)
        {
            atom = -1;
            switch (design)
            {
            case FreePathDesign.DeltaSum:
            {
                atom = ChooseByWeight(weights, rs.GenerateRandomNumber());
                return positions[atom];
            }
            case FreePathDesign.Uniform:
                return low + rs.GenerateRandomNumber() * (high - low);
            case FreePathDesign.Linear:
                return high * (1 - Math.Sqrt(rs.GenerateRandomNumber()));
            case FreePathDesign.Exponentials:
            {
                int i = ChooseByWeight(weights, rs.GenerateRandomNumber());
                return -Math.Log(1 - rs.GenerateRandomNumber()) / rates[i];
            }
            default:
                return SampleErlang(shape, rs);
            }
        }

        // The optical depth of the free flight from a surface (fp)
        public double SampleFp(VolumeServices rs)
        {
            switch (design)
            {
            case FreePathDesign.DeltaSum:
            {
                // fp is the density of a point uniform in an impulse that is chosen by its length: pf / mean = sum w_j / mean on (0, mu_j)
                double u = rs.GenerateRandomNumber() * mean, running = 0;
                int chosen = positions.Length - 1;
                for (int i = 0; i < positions.Length; ++i)
                {
                    running += weights[i] * positions[i];
                    if (u < running)
                    {
                        chosen = i;
                        break;
                    }
                }
                return rs.GenerateRandomNumber() * positions[chosen];
            }
            case FreePathDesign.Uniform:
            {
                // a point uniform in a free flight that is chosen by its length (pdf proportional to x pp(x))
                double u = rs.GenerateRandomNumber();
                double length = Math.Sqrt(low * low + u * (high * high - low * low));
                return rs.GenerateRandomNumber() * length;
            }
            case FreePathDesign.Linear:
                return high * (1 - Math.Pow(rs.GenerateRandomNumber(), 1.0 / 3));
            case FreePathDesign.Exponentials:
            {
                // fp = sum (w_i / rate_i / mean) rate_i exp(-rate_i tau)
                double u = rs.GenerateRandomNumber() * mean, running = 0;
                int chosen = rates.Length - 1;
                for (int i = 0; i < rates.Length; ++i)
                {
                    running += weights[i] / rates[i];
                    if (u < running)
                    {
                        chosen = i;
                        break;
                    }
                }
                return -Math.Log(1 - rs.GenerateRandomNumber()) / rates[chosen];
            }
            default:
            {
                // fp is the mean of the Erlang densities of the shapes 1 to k
                int j = Math.Min(shape - 1, (int)(rs.GenerateRandomNumber() * shape));
                return SampleErlang(j + 1, rs);
            }
            }
        }

        // The share that an impulse has at the optical depth of a wavelength over that of the impulse that was drawn: the weights of the
        // impulses at that depth over the weight of the one drawn, zero where there is none
        public double AtomRatio(double tau, int atom)
        {
            for (int i = 0; i < positions.Length; ++i)
            {
                if (Math.Abs(tau - positions[i]) <= 1e-6 * Math.Max(1, positions[i]))
                {
                    return weights[i] / weights[atom];
                }
            }
            return 0;
        }

        private double SampleErlang(int k, VolumeServices rs)
        {
            double product = 1;
            for (int j = 0; j < k; ++j)
            {
                product *= Math.Max(1 - rs.GenerateRandomNumber(), 1e-300);
            }
            return -Math.Log(product) / rate;
        }

        private static int ChooseByWeight(double[] weights, double u)
        {
            double running = 0;
            for (int i = 0; i < weights.Length; ++i)
            {
                running += weights[i];
                if (u < running)
                {
                    return i;
                }
            }
            return weights.Length - 1;
        }

        private FreePathDesign design;
        private double[] positions, weights, rates;
        private double low, high, rate;
        private int shape;
    }

    // The optical depth along a ray, by wavelength: exact where the extinction is the same everywhere, the integral of the extinction
    // by adaptive Gauss-Legendre quadrature over the segments of the majorant of the medium elsewhere
    public sealed unsafe class OpticalDepthPath
    {
        private struct Piece
        {
            public double start, end;
            // (the cumulative optical depth by wavelength at the start of the piece, and for a piece of constant extinction that extinction)
            public double[] before;
            public SampledSpectrum sigma;
            public bool constant;
        }

        private const int Wavelengths = NSpectrumSamples;
        private static readonly double[] GaussNodes = { -0.8611363115940526, -0.3399810435848563, 0.3399810435848563, 0.8611363115940526 };
        private static readonly double[] GaussWeights = { 0.3478548451374538, 0.6521451548625461, 0.6521451548625461, 0.3478548451374538 };

        public OpticalDepthPath(Medium medium, Ray ray, double distance, SampledWavelengths lambda, double tolerance)
        {
            this.medium = medium;
            this.ray = new Ray(ray.o, Normalize(ray.d), ray.time);
            this.lambda = lambda;
            this.tolerance = tolerance;
            List<Piece> list = new List<Piece>();
            double[] running = new double[Wavelengths];
            if (Volume.Uniform(medium))
            {
                MediumProperties mp = medium.SamplePoint(this.ray.o, this.ray.d, lambda, ray.time);
                AddConstant(list, running, 0, distance, mp.sigma_a + mp.sigma_s);
            }
            else
            {
                RayMajorantIterator iterator = medium.SampleRay(this.ray, (Float)distance, lambda, new ScratchBuffer());
                double last = 0;
                while (true)
                {
                    pstd.optional<RayMajorantSegment> next = iterator.Next();
                    if (!next)
                    {
                        break;
                    }
                    RayMajorantSegment segment = next.value();
                    double a = Math.Max(segment.tMin, last), b = Math.Min(segment.tMax, distance);
                    if (a > last)
                    {
                        // (a gap between segments has no medium)
                        AddConstant(list, running, last, a, new SampledSpectrum(0f));
                    }
                    if (b > a)
                    {
                        if (!(segment.sigma_maj.MaxComponentValue() > 0))
                        {
                            AddConstant(list, running, a, b, new SampledSpectrum(0f));
                        }
                        else
                        {
                            if (double.IsPositiveInfinity(b))
                            {
                                // (a segment without end that is not empty: the extinction at a distance of 64 mean free paths of the majorant goes on)
                                double reach = a + 64 / segment.sigma_maj.MaxComponentValue();
                                AddQuadrature(list, running, a, reach);
                                MediumProperties far = medium.SamplePoint(this.ray.Apply((Float)reach), this.ray.d, lambda, ray.time);
                                AddConstant(list, running, reach, b, far.sigma_a + far.sigma_s);
                            }
                            else
                            {
                                AddQuadrature(list, running, a, b);
                            }
                        }
                        last = b;
                    }
                }
                if (last < distance)
                {
                    AddConstant(list, running, last, distance, new SampledSpectrum(0f));
                }
            }
            pieces = list.ToArray();
            total = new SampledSpectrum(0f);
            for (int i = 0; i < Wavelengths; ++i)
            {
                total[i] = (Float)running[i];
            }
            totals = running;
        }

        // The optical depth of the whole path, by wavelength
        public SampledSpectrum Total
        {
            get { return total; }
        }

        public double TotalOf(int wavelength)
        {
            return totals[wavelength];
        }

        // The optical depth up to the distance s, by wavelength
        public double[] At(double s)
        {
            double[] tau = new double[Wavelengths];
            if (pieces.Length == 0)
            {
                return tau;
            }
            int k = FindPiece(s);
            Piece piece = pieces[k];
            double upper = Math.Min(s, piece.end);
            for (int i = 0; i < Wavelengths; ++i)
            {
                double inside = piece.constant ? (double.IsPositiveInfinity(upper) ? (piece.sigma[i] > 0 ? double.PositiveInfinity : 0) : piece.sigma[i] * (upper - piece.start)) : Quadrature(piece.start, upper, i);
                tau[i] = piece.before[i] + inside;
            }
            return tau;
        }

        // The distance at which the optical depth of the wavelength is tau; false if it is more than the path has
        public bool Invert(double tau, int wavelength, out double s)
        {
            s = 0;
            if (!(tau < totals[wavelength]))
            {
                return false;
            }
            int low = 0, high = pieces.Length - 1;
            while (low < high)
            {
                int middle = (low + high + 1) / 2;
                if (pieces[middle].before[wavelength] <= tau)
                {
                    low = middle;
                }
                else
                {
                    high = middle - 1;
                }
            }
            Piece piece = pieces[low];
            double need = tau - piece.before[wavelength];
            if (piece.constant)
            {
                s = piece.start + need / piece.sigma[wavelength];
                return true;
            }
            double a = piece.start, b = piece.end;
            for (int step = 0; step < 60; ++step)
            {
                double middle = 0.5 * (a + b);
                if (Quadrature(piece.start, middle, wavelength) < need)
                {
                    a = middle;
                }
                else
                {
                    b = middle;
                }
            }
            s = 0.5 * (a + b);
            return true;
        }

        private int FindPiece(double s)
        {
            int low = 0, high = pieces.Length - 1;
            while (low < high)
            {
                int middle = (low + high + 1) / 2;
                if (pieces[middle].start <= s)
                {
                    low = middle;
                }
                else
                {
                    high = middle - 1;
                }
            }
            return low;
        }

        private void AddConstant(List<Piece> list, double[] running, double a, double b, SampledSpectrum sigma)
        {
            Piece piece = new Piece();
            piece.start = a;
            piece.end = b;
            piece.constant = true;
            piece.sigma = sigma;
            piece.before = (double[])running.Clone();
            list.Add(piece);
            for (int i = 0; i < Wavelengths; ++i)
            {
                if (sigma[i] > 0)
                {
                    running[i] += double.IsPositiveInfinity(b) ? double.PositiveInfinity : sigma[i] * (b - a);
                }
            }
        }

        // The extinction of the medium at the distance, by wavelength
        private SampledSpectrum Extinction(double s)
        {
            MediumProperties mp = medium.SamplePoint(ray.Apply((Float)s), ray.d, lambda, ray.time);
            return mp.sigma_a + mp.sigma_s;
        }

        // Four point Gauss-Legendre of the extinction over [a, b], of one wavelength
        private double Quadrature(double a, double b, int wavelength)
        {
            if (!(b > a))
            {
                return 0;
            }
            double half = 0.5 * (b - a), centre = 0.5 * (a + b), sum = 0;
            for (int node = 0; node < GaussNodes.Length; ++node)
            {
                sum += GaussWeights[node] * Extinction(centre + half * GaussNodes[node])[wavelength];
            }
            return sum * half;
        }

        private void QuadratureAll(double a, double b, double[] result)
        {
            double half = 0.5 * (b - a), centre = 0.5 * (a + b);
            for (int i = 0; i < Wavelengths; ++i)
            {
                result[i] = 0;
            }
            for (int node = 0; node < GaussNodes.Length; ++node)
            {
                SampledSpectrum sigma = Extinction(centre + half * GaussNodes[node]);
                for (int i = 0; i < Wavelengths; ++i)
                {
                    result[i] += GaussWeights[node] * sigma[i] * half;
                }
            }
        }

        // The pieces of [a, b], each by four point Gauss-Legendre, halved until the integral of the halves is that of the whole to the tolerance
        private void AddQuadrature(List<Piece> list, double[] running, double a, double b)
        {
            Refine(list, running, a, b, 0);
        }

        private void Refine(List<Piece> list, double[] running, double a, double b, int depth)
        {
            double[] whole = new double[Wavelengths], first = new double[Wavelengths], second = new double[Wavelengths];
            double middle = 0.5 * (a + b);
            QuadratureAll(a, b, whole);
            QuadratureAll(a, middle, first);
            QuadratureAll(middle, b, second);
            bool accepted = depth >= 14;
            if (!accepted)
            {
                accepted = true;
                for (int i = 0; i < Wavelengths; ++i)
                {
                    double halves = first[i] + second[i];
                    // (a floor under the scale of the integral, so that an empty piece is not refined for ever)
                    if (Math.Abs(whole[i] - halves) > tolerance * Math.Max(halves, 1e-9))
                    {
                        accepted = false;
                        break;
                    }
                }
            }
            if (accepted)
            {
                AddPiece(list, running, a, middle, first);
                AddPiece(list, running, middle, b, second);
                return;
            }
            Refine(list, running, a, middle, depth + 1);
            Refine(list, running, middle, b, depth + 1);
        }

        private void AddPiece(List<Piece> list, double[] running, double a, double b, double[] integral)
        {
            Piece piece = new Piece();
            piece.start = a;
            piece.end = b;
            piece.constant = false;
            piece.before = (double[])running.Clone();
            list.Add(piece);
            for (int i = 0; i < Wavelengths; ++i)
            {
                running[i] += integral[i];
            }
        }

        private readonly Medium medium;
        private readonly Ray ray;
        private readonly SampledWavelengths lambda;
        private readonly double tolerance;
        private readonly Piece[] pieces;
        private readonly SampledSpectrum total;
        private readonly double[] totals;
    }

    // FreePathVolume Definition: Algorithm 1 of Bitterli et al. (2018) for the volume of a medium with a designed free-flight distribution. The
    // walk is that of "scattering" "multiple" with the kernel of the segment in place of the transmittance; the spectral densities of the
    // path are those of the free flight of each wavelength at its own optical depth.
    public sealed unsafe class FreePathVolume : Volume
    {
        public FreePathVolume(VolumeContext ctx, Medium medium) : base(ctx, medium)
        {
            kernel = medium.freePath;
        }

        // Whether a medium that overlaps others has a designed free flight (not supported: the free flights of overlapping media are not defined)
        public static bool HasFreePathChildren(CompositeMedium composite)
        {
            Medium[] children = composite.Children();
            for (int k = 0; k < children.Length; ++k)
            {
                if (children[k].freePath != null)
                {
                    return true;
                }
            }
            return false;
        }

        private static bool Near(Point3f a, Point3f b)
        {
            return DistanceSquared(a, b) <= 1e-6f * (1 + LengthSquared(new Vector3f(a)));
        }

        // pdf of the optical depth of the free flight of the segment, and its kernel, by what the start is
        private double Survival(bool fromCollision, double tau)
        {
            return fromCollision ? kernel.Pf(tau) : kernel.Ff(tau);
        }

        public override bool Integrate(VolumeServices rs, Ray wi, out SampledSpectrum L, out SampledSpectrum transmittance, out SampledSpectrum weight,
                                       out Point3f P, out Ray wo, out VolumeGeometry g)
        {
            Vector3f direction = Normalize(wi.d);
            Ray ray = new Ray(wi.o, direction, wi.time);
            Float distance;
            bool hit = rs.GetNearestHit(wi, out P, out distance, out g);
            transmittance = new SampledSpectrum(1f);
            L = new SampledSpectrum(0f);
            wo = new Ray(P, wi.d, wi.time);
            SampledWavelengths lambda = m_ctx.lambda;

            // The segment: it goes on behind a surface that it only passed (the optical depth and the draw are kept), or starts here
            bool fromCollision;
            double tauStar;
            int atom = -1;
            double[] tauDone = new double[NSpectrumSamples];
            SampledSpectrum rho = new SampledSpectrum(1f);
            if (m_ctx.freePathPieceMedium == medium && Near(wi.o, m_ctx.freePathPieceEnd) && Dot(direction, m_ctx.freePathPieceDirection) > 0.999999f)
            {
                fromCollision = m_ctx.freePathFromCollision;
                tauStar = m_ctx.freePathTauStar;
                atom = m_ctx.freePathAtom;
                tauDone = (double[])m_ctx.freePathTauDone.Clone();
                rho = m_ctx.freePathRho;
            }
            else
            {
                fromCollision = m_ctx.freePathCollisionMedium == medium && Near(wi.o, m_ctx.freePathCollision);
                tauStar = fromCollision ? kernel.SamplePp(rs, out atom) : kernel.SampleFp(rs);
            }
            m_ctx.freePathPieceMedium = null;
            m_ctx.freePathCollisionMedium = null;

            double reach = IsInf(distance) ? double.PositiveInfinity : distance;
            OpticalDepthPath path = new OpticalDepthPath(medium, ray, reach, lambda, kernel.quadratureTolerance);
            double remaining = tauStar - tauDone[0];
            double s;
            if (remaining > 0 && path.Invert(remaining, 0, out s))
            {
                // A collision at the distance s, where the optical depth of the wavelength that samples is that of the draw
                double[] tauHere = path.At(s);
                double[] tau = new double[NSpectrumSamples];
                for (int i = 0; i < NSpectrumSamples; ++i)
                {
                    tau[i] = tauDone[i] + tauHere[i];
                }
                tau[0] = tauStar;
                P = ray.Apply((Float)s);
                MediumProperties mp = medium.SamplePoint(P, direction, lambda, wi.time);
                SampledSpectrum sigma_t = mp.sigma_a + mp.sigma_s;
                SampledSpectrum kernelOverPdf = new SampledSpectrum(0f), density = new SampledSpectrum(0f);
                double p0 = 0;
                bool impulses = fromCollision && kernel.Atomic;
                if (!impulses)
                {
                    p0 = sigma_t[0] * (fromCollision ? kernel.Pp(tauStar) : kernel.Fp(tauStar));
                }
                for (int i = 0; i < NSpectrumSamples; ++i)
                {
                    if (!(sigma_t[i] > 0) || !(rho[i] > 0))
                    {
                        continue;
                    }
                    if (impulses)
                    {
                        // (the impulses have a density in the distance only: the kernel and the density of a wavelength are its impulse over that of the draw)
                        double ratio = kernel.AtomRatio(tau[i], atom);
                        kernelOverPdf[i] = (Float)(ratio / sigma_t[i] / rho[i]);
                        density[i] = (Float)(ratio / rho[i]);
                    }
                    else if (p0 > 0)
                    {
                        double kernelHere = fromCollision ? kernel.Pp(tau[i]) : kernel.Pf(tau[i]);
                        double pdfHere = sigma_t[i] * (fromCollision ? kernel.Pp(tau[i]) : kernel.Fp(tau[i]));
                        kernelOverPdf[i] = (Float)(kernelHere / p0 / rho[i]);
                        density[i] = (Float)(pdfHere / p0 / rho[i]);
                    }
                }
                SampledSpectrum densityOfPath = m_ctx.r * density;
                if ((bool)mp.Le && (bool)densityOfPath)
                {
                    SampledSpectrum layered = m_ctx.emissionWeight * m_ctx.EmissionPointWeight(P, sigma_t) * kernelOverPdf * mp.sigma_a * mp.Le / densityOfPath.Average();
                    L += layered;
                    rs.NoteLayer(m_ctx.medium.layer, layered);
                }
                weight = kernelOverPdf * mp.sigma_s;
                m_ctx.r = densityOfPath;
                g = new VolumeGeometry();
                g.isSurface = false;
                g.phase = mp.phase;
                g.scatter = new MediumInteraction(P, -wi.d, wi.time, medium, mp.phase);
                wo = new Ray(P, wi.d, wi.time);
                m_ctx.freePathCollisionMedium = medium;
                m_ctx.freePathCollision = P;
                return true;
            }

            // No collision before the surface (or the end of the ray): the kernel of the segment so far over the probability of the draw
            // being longer (the weights of the pieces of a segment multiply to that of the whole)
            SampledSpectrum newRho = new SampledSpectrum(0f);
            double[] tauEnd = new double[NSpectrumSamples];
            for (int i = 0; i < NSpectrumSamples; ++i)
            {
                tauEnd[i] = tauDone[i] + path.TotalOf(i);
            }
            double heroSurvival = Survival(fromCollision, tauEnd[0]);
            if (!(heroSurvival > 0))
            {
                weight = new SampledSpectrum(0f);
                return false;
            }
            for (int i = 0; i < NSpectrumSamples; ++i)
            {
                newRho[i] = (Float)(Survival(fromCollision, tauEnd[i]) / heroSurvival);
            }
            weight = new SampledSpectrum(0f);
            for (int i = 0; i < NSpectrumSamples; ++i)
            {
                weight[i] = rho[i] > 0 ? newRho[i] / rho[i] : 0;
            }
            m_ctx.r *= weight;
            if (hit)
            {
                m_ctx.freePathPieceMedium = medium;
                m_ctx.freePathPieceEnd = P;
                m_ctx.freePathPieceDirection = direction;
                m_ctx.freePathFromCollision = fromCollision;
                m_ctx.freePathTauStar = tauStar;
                m_ctx.freePathAtom = atom;
                m_ctx.freePathTauDone = tauEnd;
                m_ctx.freePathRho = newRho;
            }
            return hit;
        }

        // The kernel of a piece of a connection (VolumePathSupport.ShadowTransmittance says what its ends are): the kernel of the pieces that
        // follow one another in the medium is that of their sum, so a piece gives the kernel of the optical depth so far over the kernel of
        // that of the pieces before it (the kernel of a segment that ends at a surface where the pieces end), and the last piece, which
        // knows whether the connection ends at a scatterer, ends the product with the kernel of that end
        public override SampledSpectrum Transmittance(VolumeServices rs, Point3f P0, Point3f P1)
        {
            Vector3f d = P1 - P0;
            Float length = Length(d);
            SampledSpectrum T = new SampledSpectrum(1f);
            if (!(length > 0))
            {
                return T;
            }
            Ray ray = new Ray(P0, d / length, m_ctx.time);
            OpticalDepthPath path = new OpticalDepthPath(medium, ray, length, m_ctx.lambda, kernel.quadratureTolerance);
            bool chain = m_ctx.kernelChainActive;
            double[] before = new double[NSpectrumSamples];
            bool origin = false;
            if (chain)
            {
                if (m_ctx.kernelChainMedium == medium && m_ctx.freePathChainTau != null)
                {
                    before = m_ctx.freePathChainTau;
                    origin = m_ctx.freePathChainOrigin;
                }
                else
                {
                    origin = m_ctx.kernelOriginCollision;
                    m_ctx.kernelChainMedium = medium;
                }
            }
            bool target = chain && m_ctx.kernelTargetCollision;
            double[] after = new double[NSpectrumSamples];
            for (int i = 0; i < NSpectrumSamples; ++i)
            {
                after[i] = before[i] + path.TotalOf(i);
                double divisor = origin ? kernel.Pf(before[i]) : kernel.Ff(before[i]);
                double numerator = target ? (origin ? kernel.Pp(after[i]) : kernel.Pf(after[i])) : (origin ? kernel.Pf(after[i]) : kernel.Ff(after[i]));
                T[i] = divisor > 0 ? (Float)(numerator / divisor) : 0;
            }
            if (chain)
            {
                m_ctx.freePathChainTau = after;
                m_ctx.freePathChainOrigin = origin;
            }
            return T;
        }

        // What the medium emits along the piece towards its first point, seen from a surface (a scatterer at the first point sees it at the kernel
        // pp, which the chain of the pieces says): the integral of the kernel of the optical depth to the point times the absorption and the emission
        // there. It is estimated at a point drawn along the piece with the density of the free flight of a segment, as Integrate does.
        public override SampledSpectrum Emission(VolumeServices rs, Point3f P0, Point3f P1)
        {
            SampledSpectrum result = new SampledSpectrum(0f);
            Vector3f d = P1 - P0;
            Float length = Length(d);
            if (!(length > 0))
            {
                return result;
            }
            Vector3f direction = d / length;
            Ray ray = new Ray(P0, direction, m_ctx.time);
            SampledWavelengths lambda = m_ctx.lambda;
            OpticalDepthPath path = new OpticalDepthPath(medium, ray, IsInf(length) ? double.PositiveInfinity : length, lambda, kernel.quadratureTolerance);
            // (the pieces of a ray in the medium are one segment: the optical depth so far, and whether the segment leaves a scatterer)
            bool fromCollision = false;
            double[] before = new double[NSpectrumSamples];
            if (m_ctx.kernelChainActive)
            {
                if (m_ctx.kernelChainMedium == medium && m_ctx.freePathChainTau != null)
                {
                    before = m_ctx.freePathChainTau;
                    fromCollision = m_ctx.freePathChainOrigin;
                }
                else
                {
                    fromCollision = m_ctx.kernelOriginCollision;
                }
            }
            int atom = -1;
            double tauStar = fromCollision ? kernel.SamplePp(rs, out atom) : kernel.SampleFp(rs);
            double s;
            if (!(tauStar > before[0]) || !path.Invert(tauStar - before[0], 0, out s))
            {
                return result;
            }
            double[] tauHere = path.At(s);
            for (int i = 0; i < NSpectrumSamples; ++i)
            {
                tauHere[i] += before[i];
            }
            tauHere[0] = tauStar;
            Point3f point = ray.Apply((Float)s);
            MediumProperties mp = medium.SamplePoint(point, direction, lambda, m_ctx.time);
            if (!(bool)mp.Le)
            {
                return result;
            }
            SampledSpectrum sigma_t = mp.sigma_a + mp.sigma_s;
            bool impulses = fromCollision && kernel.Atomic;
            double p0 = impulses ? 1 : sigma_t[0] * (fromCollision ? kernel.Pp(tauStar) : kernel.Fp(tauStar));
            if (!(p0 > 0))
            {
                return result;
            }
            // (the densities of the path that reaches the piece go on along it with those of the point, as TrackEmission does)
            m_ctx.emissionDensityUsed = true;
            SampledSpectrum density = new SampledSpectrum(0f);
            for (int i = 0; i < NSpectrumSamples; ++i)
            {
                if (!(sigma_t[i] > 0))
                {
                    continue;
                }
                double kernelHere, pdfHere;
                if (impulses)
                {
                    double ratio = kernel.AtomRatio(tauHere[i], atom);
                    kernelHere = ratio / sigma_t[i];
                    pdfHere = ratio;
                }
                else
                {
                    kernelHere = (fromCollision ? kernel.Pp(tauHere[i]) : kernel.Pf(tauHere[i])) / p0;
                    pdfHere = sigma_t[i] * (fromCollision ? kernel.Pp(tauHere[i]) : kernel.Fp(tauHere[i])) / p0;
                }
                result[i] = (Float)(kernelHere * mp.sigma_a[i] * mp.Le[i]);
                density[i] = (Float)pdfHere;
            }
            SampledSpectrum densityOfPath = m_ctx.emissionDensity * density;
            if (!(bool)densityOfPath)
            {
                return new SampledSpectrum(0f);
            }
            return m_ctx.EmissionPointWeight(point, sigma_t) * result / densityOfPath.Average();
        }

        private readonly FreePathKernel kernel;
    }
}
