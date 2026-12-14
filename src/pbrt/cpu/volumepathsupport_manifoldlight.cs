// (not in pbrt-v4, "mnee") What the integrators ask of the volume path support about specular manifold sampling: whether it is on, and the depth of the paths.

namespace pbrt
{
    public abstract unsafe partial class VolumePathSupport
    {
        public bool ManifoldEnabled
        {
            get { return manifold != null; }
        }

        public int PathMaxDepth
        {
            get { return maxDepth; }
        }
    }
}
