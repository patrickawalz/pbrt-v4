// (not in pbrt-v4) The frame-free representation of polarised light, "S2L2" (S. Yi, J. Na, S. Hwang, I. Hwang, M. H. Kim, "Frame-Free Representation of Polarized
// Light for Resolving Stokes Vector Singularities", ACM Transactions on Graphics 44(6), SIGGRAPH Asia 2025).
//
// The Stokes parameters of a ray are given in a frame around its direction, and no choice of frames for all the directions of the sphere is continuous (the
// hairy ball theorem), so Stokes vectors of neighbouring directions, or of the directions on both sides of a pole of the frames, cannot be interpolated or
// compared as they are. The intensity s0 and the circular polarisation s3 do not depend on the frame; the linear part (s1 + i s2) turns by 2 psi when the
// frame turns by psi, which is the transformation of a quantity of spin 2. S2L2 projects it on the spin-2 spherical harmonics of degree 2 (five complex
// coefficients of the basis of the frame, taken at the direction of the ray) and keeps s0 and s3 as they are: twelve real parameters, r0 = s0,
// r(2m + 5) + i r(2m + 6) = sqrt(4 pi / 5) conj(Y(2, m)(F)) (s1 + i s2) for m = -2 .. 2, r11 = s3. The parameters do not depend on the frame the Stokes vector
// is given in, the map is linear for one direction, has the inverse that the same basis gives, preserves the norm, and the Euclidean distance of the parameters is
// invariant to rotations of the whole of the rays.
//
// The basis is the one of the authors' tutorial: in the frame of the angles theta and phi of the direction (x toward growing theta, y toward growing phi, z the
// direction; pole on +z of the space the rays are in) and turned by e^(-2 i psi) for a frame whose x axis is at the angle psi from that frame's. The Stokes
// vectors turn as StokesVector.RotateFrame turns them, (s1 + i s2) of a frame whose x axis is at psi from the x axis of another is e^(-2 i psi) times the one of
// the other.

using System;
using System.Numerics;

namespace pbrt
{
    public struct S2L2
    {
        // (the parameters of every wavelength: r0 = s0, r1 .. r10 the spin-2 part, r11 = s3)
        public SampledSpectrum r0, r1, r2, r3, r4, r5, r6, r7, r8, r9, r10, r11;

        // sqrt(4 pi / 5), which makes the projection on the five harmonics (|Y|^2 summing to 5 / (4 pi) over m at every direction) the inverse of the sum
        private static readonly double ProjectionScale = Math.Sqrt(4.0 * Math.PI / 5.0);

        // The five spin-2 harmonics of degree 2 (m = -2 .. 2) at the direction of the frame, in the basis of the frame
        private static void Basis(PolarisationFrame frame, out Complex minusTwo, out Complex minusOne, out Complex zero, out Complex plusOne,
                                  out Complex plusTwo)
        {
            Vector3f direction = frame.z;
            double cosTheta = Math.Min(Math.Max((double)direction.z, -1.0), 1.0);
            double sinTheta = Math.Sqrt(Math.Max(0.0, 1.0 - cosTheta * cosTheta));
            // (on the poles phi is not defined: any value gives the same harmonics once they are turned to the frame)
            double phi = sinTheta > 0 ? Math.Atan2(direction.y, direction.x) : 0.0;
            double cosPhi = Math.Cos(phi), sinPhi = Math.Sin(phi);
            // The angle psi of the x axis of the frame from the direction of growing theta, in the plane around the direction
            double cosPsi = frame.x.x * (cosTheta * cosPhi) + frame.x.y * (cosTheta * sinPhi) - frame.x.z * sinTheta;
            double sinPsi = -frame.x.x * sinPhi + frame.x.y * cosPhi;
            Complex turn = new Complex(cosPsi, -sinPsi) * new Complex(cosPsi, -sinPsi);

            double fifthOverPi = Math.Sqrt(5.0 / Math.PI);
            double plus = 1.0 + cosTheta, minus = 1.0 - cosTheta;
            minusTwo = (fifthOverPi / 8.0) * plus * plus * new Complex(Math.Cos(2 * phi), -Math.Sin(2 * phi)) * turn;
            minusOne = (fifthOverPi / 4.0) * sinTheta * (-plus) * new Complex(Math.Cos(phi), -Math.Sin(phi)) * turn;
            zero = (Math.Sqrt(15.0 / (2.0 * Math.PI)) / 4.0) * sinTheta * sinTheta * turn;
            plusOne = (fifthOverPi / 4.0) * sinTheta * (-minus) * new Complex(Math.Cos(phi), Math.Sin(phi)) * turn;
            plusTwo = (fifthOverPi / 8.0) * minus * minus * new Complex(Math.Cos(2 * phi), Math.Sin(2 * phi)) * turn;
        }

        // The parameters of the linear part (s1 + i s2) at one wavelength: the real and the imaginary part of the projection on a harmonic
        private static void Project(Complex harmonic, Float s1, Float s2, out Float real, out Float imaginary)
        {
            Complex projection = ProjectionScale * Complex.Conjugate(harmonic) * new Complex(s1, s2);
            real = (Float)projection.Real;
            imaginary = (Float)projection.Imaginary;
        }

        // The parameters of a Stokes vector given in a frame (its z axis is the direction of the ray)
        public static S2L2 FromStokes(StokesVector stokes, PolarisationFrame frame)
        {
            Basis(frame, out Complex minusTwo, out Complex minusOne, out Complex zero, out Complex plusOne, out Complex plusTwo);
            S2L2 result = default;
            result.r0 = stokes.s0;
            result.r11 = stokes.s3;
            for (int i = 0; i < NSpectrumSamples; ++i)
            {
                Project(minusTwo, stokes.s1[i], stokes.s2[i], out Float real, out Float imaginary);
                result.r1[i] = real;
                result.r2[i] = imaginary;
                Project(minusOne, stokes.s1[i], stokes.s2[i], out real, out imaginary);
                result.r3[i] = real;
                result.r4[i] = imaginary;
                Project(zero, stokes.s1[i], stokes.s2[i], out real, out imaginary);
                result.r5[i] = real;
                result.r6[i] = imaginary;
                Project(plusOne, stokes.s1[i], stokes.s2[i], out real, out imaginary);
                result.r7[i] = real;
                result.r8[i] = imaginary;
                Project(plusTwo, stokes.s1[i], stokes.s2[i], out real, out imaginary);
                result.r9[i] = real;
                result.r10[i] = imaginary;
            }
            return result;
        }

        // The Stokes vector of the parameters for a ray along the z axis of the frame, in that frame
        public StokesVector ToStokes(PolarisationFrame frame)
        {
            Basis(frame, out Complex minusTwo, out Complex minusOne, out Complex zero, out Complex plusOne, out Complex plusTwo);
            StokesVector stokes = new StokesVector(r0, new SampledSpectrum(0.0f), new SampledSpectrum(0.0f), r11);
            for (int i = 0; i < NSpectrumSamples; ++i)
            {
                Complex linear = minusTwo * new Complex(r1[i], r2[i]) + minusOne * new Complex(r3[i], r4[i]) + zero * new Complex(r5[i], r6[i]) +
                                 plusOne * new Complex(r7[i], r8[i]) + plusTwo * new Complex(r9[i], r10[i]);
                linear *= ProjectionScale;
                stokes.s1[i] = (Float)linear.Real;
                stokes.s2[i] = (Float)linear.Imaginary;
            }
            return stokes;
        }

        // The parameters between two (the representation is linear, so this is the interpolation of the polarised light, whatever the directions and the frames of
        // the two were)
        public static S2L2 Interpolate(S2L2 a, S2L2 b, Float t)
        {
            S2L2 result = default;
            result.r0 = a.r0 * (1 - t) + b.r0 * t;
            result.r1 = a.r1 * (1 - t) + b.r1 * t;
            result.r2 = a.r2 * (1 - t) + b.r2 * t;
            result.r3 = a.r3 * (1 - t) + b.r3 * t;
            result.r4 = a.r4 * (1 - t) + b.r4 * t;
            result.r5 = a.r5 * (1 - t) + b.r5 * t;
            result.r6 = a.r6 * (1 - t) + b.r6 * t;
            result.r7 = a.r7 * (1 - t) + b.r7 * t;
            result.r8 = a.r8 * (1 - t) + b.r8 * t;
            result.r9 = a.r9 * (1 - t) + b.r9 * t;
            result.r10 = a.r10 * (1 - t) + b.r10 * t;
            result.r11 = a.r11 * (1 - t) + b.r11 * t;
            return result;
        }

        // The distance of the polarised light of two rays at one wavelength: the Euclidean norm of the difference of the parameters (a pseudometric: zero light at
        // two directions is at distance zero)
        public static double Distance(S2L2 a, S2L2 b, int wavelength)
        {
            double sum = 0;
            sum += Square(a.r0[wavelength] - b.r0[wavelength]);
            sum += Square(a.r1[wavelength] - b.r1[wavelength]);
            sum += Square(a.r2[wavelength] - b.r2[wavelength]);
            sum += Square(a.r3[wavelength] - b.r3[wavelength]);
            sum += Square(a.r4[wavelength] - b.r4[wavelength]);
            sum += Square(a.r5[wavelength] - b.r5[wavelength]);
            sum += Square(a.r6[wavelength] - b.r6[wavelength]);
            sum += Square(a.r7[wavelength] - b.r7[wavelength]);
            sum += Square(a.r8[wavelength] - b.r8[wavelength]);
            sum += Square(a.r9[wavelength] - b.r9[wavelength]);
            sum += Square(a.r10[wavelength] - b.r10[wavelength]);
            sum += Square(a.r11[wavelength] - b.r11[wavelength]);
            return Math.Sqrt(sum);
        }

        private static double Square(double value)
        {
            return value * value;
        }
    }
}
