// "integralvolpath": the path estimator of SmallUPBP's VolPathTracer (Vevoda, Sik, Davidovic, Georgiev, Krivanek; MIT licence), on the
// production volume framework. Each ray of the path is a sum over the segments of a volume (Volume.Integrate), the weights of the strategies
// are the ones of the spectral ratios of the path (not SmallUPBP's scalar densities, which break on volumes of different colour), and the
// version of the estimator ("version": "mis", "direct", "light", "specularonly") and "minpathlength" are SmallUPBP's. It carries the
// polarisation of the light ("bool polarised"), the noise-aware sampling of the progressive render and the light layers, as "volpath" does.
using System.Collections.Generic;

namespace pbrt
{
    public sealed unsafe class IntegralVolPathIntegrator : ProductionPathIntegrator
    {
        public IntegralVolPathIntegrator(int maxDepth, Camera camera, Sampler sampler, Primitive aggregate, List<Light> lights, string lightSampleStrategy)
            : base(maxDepth, camera, sampler, aggregate, lights, lightSampleStrategy)
        {
        }

        public override string ToString()
        {
            return StringPrintf("[ IntegralVolPathIntegrator version: %d minDepth: %d ]", (int)version, minDepth);
        }
    }
}
