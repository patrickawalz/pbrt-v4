// (not in pbrt-v4) cpu/pathstate.cs
//
// The throughput of a path and its updates, shared by the integrators that walk paths (volpath, bdpt). Each integrator keeps
// its own loop and its own order of random numbers; what is common is how the throughput changes at a null collision, at a real
// scattering in a medium, at the end of a segment, at a Russian roulette and at a coat that the path passes through. The
// polarised state mirrors every scalar factor of the throughput, so these updates are written once for both.

using System;
using static pbrt.pbrt;
using PLight = pbrt.PolarisedLightSystem.Light;
using PAttenuation = pbrt.PolarisedLightSystem.Attenuation;

namespace pbrt
{

    // PathState Definition
    public struct PathState
    {
        // The scalar throughput
        public SampledSpectrum beta;
        // The Mueller matrix of the throughput of a camera path, and the Stokes vector of the throughput of a light path
        public PAttenuation pa;
        public PLight pl;
        public bool fromCamera;
        public bool polarised;
        public PathState(SampledSpectrum beta, PAttenuation pa, PLight pl, bool fromCamera, bool polarised)
        {
            this.beta = beta;
            this.pa = pa;
            this.pl = pl;
            this.fromCamera = fromCamera;
            this.polarised = polarised;
        }

        public void Scale(SampledSpectrum w)
        {
            beta *= w;
            ScalePolarised(w);
        }

        // The same factor on the polarised state alone
        private void ScalePolarised(SampledSpectrum w)
        {
            if (!polarised)
            {
                return;
            }
            if (fromCamera)
            {
                pa *= w;
            }
            else
            {
                pl *= w;
            }
        }

        // The Mueller matrix of a scattering (a camera path applies it to what comes later, a light path to what came before)
        public void Apply(PAttenuation M)
        {
            if (!polarised)
            {
                return;
            }
            if (fromCamera)
            {
                pa *= M;
            }
            else
            {
                pl = M * pl;
            }
        }

        // The scattering of a sampled BSDF direction at a surface: the scalar weight, and the Mueller matrix, which smooth
        // dielectrics and conductors polarise and every other scattering depolarises
        // pathMatrix (when pathPolarised) is the matrix of the path that the BxDF sampled, with the weight of one.
        public void ScatterSurface(BSDF bsdf, SurfaceInteraction isect, Vector3f wo, BSDFSample bs, TransportMode mode, bool pathPolarised,
                                   PAttenuation pathMatrix)
        {
            SampledSpectrum w = bs.f * AbsDot(bs.wi, isect.shading.n) / bs.pdf;
            beta *= w;
            if (polarised)
            {
                PAttenuation A;
                if (pathPolarised)
                {
                    A = pathMatrix * w;
                }
                else if (!PolarisedPathIntegrator.SpecularAttenuation(bsdf, isect, wo, bs, mode, out A) &&
                         !PolarisedPathIntegrator.RoughAttenuation(bsdf, isect, wo, bs.wi, w, mode, out A))
                {
                    A = PAttenuation.Lambert(w);
                }
                Apply(A);
            }
        }

        // The scattering of a sampled phase function direction in a medium: only the Rayleigh part polarises
        public void ScatterPhase(PhaseFunction phase, Vector3f wo, BSDFSample ps)
        {
            SampledSpectrum w = ps.f / ps.pdf;
            beta *= w;
            if (polarised)
            {
                if (!PolarisedPathIntegrator.PhaseAttenuation(phase, wo, ps.wi, fromCamera, out PAttenuation M))
                {
                    M = PAttenuation.Lambert(new SampledSpectrum(1.0f));
                }
                M *= w;
                Apply(M);
            }
        }

        // The weight of a path that survives a Russian roulette that ended it with probability q
        public void SurviveRoulette(Float q)
        {
            beta /= 1 - q;
            ScalePolarised(new SampledSpectrum(1 / (1 - q)));
        }
    }

}  // namespace pbrt
