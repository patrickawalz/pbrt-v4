// (not in pbrt-v4) volumeaggregate.cs
//
// The volume aggregate of J. Fong, M. Wrenninge, C. Kulla and R. Habel, "Production Volume Rendering" (SIGGRAPH 2017 course),
// section 6: many volumes that share space, integrated as one without their boundaries.
//
//     class VolumeAggregate {                      class Volume {
//         class Iterator {                             virtual float extinction(const Point &p, float time, float filterWidth);
//             float start() const;                     virtual std::pair<float, float> extinctionMinMax(const Region &r);
//             float end() const;                       virtual PhaseFunction* phaseFunction();
//             float maxExtinction() const;         };
//             float minExtinction() const;
//             bool finished() const;
//             void operator++();
//             int numVolumes() const;
//             const Volume* volumes() const;
//         }
//         void insert(const Volume *v);
//         Iterator iterator(const Ray &ray) const;
//     };
//
// The structure (section 6.8). An octree spans the region of all the volumes. Each node has the list of the volumes that
// overlap it (even partly) and the largest and smallest extinction over it. A node is divided while
// (max(R) - min(R)) * diag(R) > T (T between 1 and 4 in the course), whatever the boundaries of the volumes are, and (section
// 6.11) while it is larger than a volume that it holds. A ray walks the leaves in order: the intervals of integration are the
// nodes, not the volumes, so their number does not grow with the number of volumes crossed.
//
// The volumes answer what listing 25 asks. extinction() at a point is Medium.SamplePoint(); extinctionMinMax() over a region
// is Medium.AggregateRegion() with Medium.AggregateExtinction(): the grid of majorants that each medium of pbrt-v4 has, read
// over the region, and, for the media that have one, the grid of the smallest densities (MajorantGrid.minima): the minimum of
// a node is the sum over the volumes that wholly cover it of the smallest density of each there. Nothing is filtered (pbrt's
// media are point sampled: no filter width, and the meta-properties are computed once, when the scene is made, not on the fly).
//
// Kutz et al. 2017 in the aggregate ("tracker" "decomposition", "spectral" "tracking" of the aggregate medium): the control
// component of a node is those smallest densities with the coefficients of their volumes; a collision of it belongs to one
// volume and needs no lookup of any. Spectral tracking chooses among the scatterings of the volumes and the null collision.
//
// Here the aggregate is a medium, `MakeNamedMedium "name" "string type" "aggregate" "string members" [ ... ]`, of media that
// have an extent of their own (grid, rgbgrid, nanovdb, cloud, texture) and that were made before it. The members need no
// geometry. A ray is in the aggregate the way it is in any medium (the camera medium, the inside of a surface). The volume
// integrator of the medium integrates it (aggregatemedium.cs), for the settings of the medium: a ray tracks the intervals of the
// iterator, and the collision belongs to one member chosen by its scattering coefficient (section 3.9). The first aggregate
// integrated itself, with its own walk (the tracking of listing 26 over the iterator); that walk is gone.

using System;
using System.Collections.Generic;

namespace pbrt
{
    using static pbrt;

    // AggregateMember Definition: a volume of an aggregate with what it says of itself
    public sealed unsafe class AggregateMember
    {
        public AggregateMember(Medium medium, FileLoc loc)
        {
            this.medium = medium;
            if (!medium.AggregateRegion(out mediumBounds, out renderFromMedium, out grid))
            {
                ErrorExit(loc, StringPrintf("%s: a medium without an extent of its own cannot be in an aggregate.", medium));
            }
            renderBounds = renderFromMedium.Apply(mediumBounds);
            // The largest extinction of density 1 over the visible wavelengths, for the heuristic of the subdivision
            scalarExtinction = 0;
            for (int i = 0; i < 16; ++i)
            {
                SampledSpectrum sigma = medium.AggregateExtinction(SampledWavelengths.SampleUniform((i + 0.5f) / 16));
                scalarExtinction = std.max(scalarExtinction, sigma.MaxComponentValue());
            }
            // The size of a cell of the grid: a node smaller than it learns nothing more
            Float extent = Length(renderBounds.Diagonal());
            int finest = grid != null ? std.max(grid.res.x, std.max(grid.res.y, grid.res.z)) : 1;
            cellSize = extent / finest;
        }

        public bool Inside(Point3f p)
        {
            return pbrt.Inside(renderFromMedium.ApplyInverse(p), mediumBounds);
        }

        // The largest density over a box of render space (extinctionMinMax of listing 25; the minimum is not known)
        public Float MaxDensity(Bounds3f box)
        {
            if (!Overlaps(box, renderBounds))
            {
                return 0;
            }
            if (grid == null)
            {
                return 1;
            }
            Point3f lo = new Point3f(Infinity, Infinity, Infinity), hi = new Point3f(-Infinity, -Infinity, -Infinity);
            for (int corner = 0; corner < 8; ++corner)
            {
                Point3f p = renderFromMedium.ApplyInverse(box.Corner(corner));
                lo = Min(lo, p);
                hi = Max(hi, p);
            }
            Vector3f a = mediumBounds.Offset(lo), b = mediumBounds.Offset(hi);
            int* first = stackalloc int[3];
            int* last = stackalloc int[3];
            for (int axis = 0; axis < 3; ++axis)
            {
                if (b[axis] < 0 || a[axis] > 1)
                {
                    return 0;
                }
                int n = grid.res[axis];
                first[axis] = Clamp((int)std.floor(a[axis] * n), 0, n - 1);
                last[axis] = Clamp((int)std.floor(b[axis] * n), 0, n - 1);
            }
            Float largest = 0;
            for (int z = first[2]; z <= last[2]; ++z)
            {
                for (int y = first[1]; y <= last[1]; ++y)
                {
                    for (int x = first[0]; x <= last[0]; ++x)
                    {
                        largest = std.max(largest, grid.Lookup(x, y, z));
                    }
                }
            }
            return largest;
        }

        // The smallest density over a box of render space, where the volume knows it (a grid of minima) and the box is
        // wholly inside the volume; zero otherwise
        public Float MinDensity(Bounds3f box)
        {
            if (grid == null || grid.minima == null)
            {
                return 0;
            }
            Point3f lo = new Point3f(Infinity, Infinity, Infinity), hi = new Point3f(-Infinity, -Infinity, -Infinity);
            for (int corner = 0; corner < 8; ++corner)
            {
                Point3f p = renderFromMedium.ApplyInverse(box.Corner(corner));
                if (!pbrt.Inside(p, mediumBounds))
                {
                    return 0;
                }
                lo = Min(lo, p);
                hi = Max(hi, p);
            }
            Vector3f a = mediumBounds.Offset(lo), b = mediumBounds.Offset(hi);
            int* first = stackalloc int[3];
            int* last = stackalloc int[3];
            for (int axis = 0; axis < 3; ++axis)
            {
                int n = grid.res[axis];
                first[axis] = Clamp((int)std.floor(a[axis] * n), 0, n - 1);
                last[axis] = Clamp((int)std.floor(b[axis] * n), 0, n - 1);
            }
            Float smallest = Infinity;
            for (int z = first[2]; z <= last[2]; ++z)
            {
                for (int y = first[1]; y <= last[1]; ++y)
                {
                    for (int x = first[0]; x <= last[0]; ++x)
                    {
                        smallest = std.min(smallest, grid.minima[x + grid.res.x * (y + grid.res.y * z)]);
                    }
                }
            }
            return IsInf(smallest) ? 0 : smallest;
        }

        // The mean density over a box of render space, by the means of the cells of the grid that it touches (zero where the
        // box is not wholly in the volume or the means are not known): a control for the estimators that take one
        // (aggregatemedium.cs), which any value serves without bias
        public Float MeanDensity(Bounds3f box)
        {
            if (grid == null || grid.averages == null)
            {
                return 0;
            }
            Point3f lo = new Point3f(Infinity, Infinity, Infinity), hi = new Point3f(-Infinity, -Infinity, -Infinity);
            for (int corner = 0; corner < 8; ++corner)
            {
                Point3f p = renderFromMedium.ApplyInverse(box.Corner(corner));
                if (!pbrt.Inside(p, mediumBounds))
                {
                    return 0;
                }
                lo = Min(lo, p);
                hi = Max(hi, p);
            }
            Vector3f a = mediumBounds.Offset(lo), b = mediumBounds.Offset(hi);
            int* first = stackalloc int[3];
            int* last = stackalloc int[3];
            for (int axis = 0; axis < 3; ++axis)
            {
                int n = grid.res[axis];
                first[axis] = Clamp((int)std.floor(a[axis] * n), 0, n - 1);
                last[axis] = Clamp((int)std.floor(b[axis] * n), 0, n - 1);
            }
            Float sum = 0;
            int count = 0;
            for (int z = first[2]; z <= last[2]; ++z)
            {
                for (int y = first[1]; y <= last[1]; ++y)
                {
                    for (int x = first[0]; x <= last[0]; ++x)
                    {
                        sum += grid.averages[x + grid.res.x * (y + grid.res.y * z)];
                        ++count;
                    }
                }
            }
            return count > 0 ? sum / count : 0;
        }

        public Medium medium;
        public Bounds3f mediumBounds, renderBounds;
        public Transform renderFromMedium;
        public MajorantGrid grid;
        public Float scalarExtinction, cellSize;
    }

    // VolumeAggregate Definition
    public sealed unsafe class VolumeAggregate
    {
        // A node of the octree: its box, the volumes that overlap it with the largest density of each over the box, and the
        // largest and smallest extinction over it. firstChild is -1 for a leaf.
        public sealed class Node
        {
            public Bounds3f box;
            public int firstChild = -1;
            public int[] volumes;
            public Float[] maxDensity, minDensity, meanDensity;
            public Float maxExtinction, minExtinction;
        }

        public VolumeAggregate(Float threshold, int maxDepth)
        {
            this.threshold = threshold;
            this.maxDepth = maxDepth;
        }

        // insert() of the course. The octree is built by Build() once every volume is in.
        public void Insert(AggregateMember volume)
        {
            members.Add(volume);
        }

        public void Build()
        {
            nodes.Clear();
            Bounds3f all = new Bounds3f();
            int[] every = new int[members.Count];
            for (int i = 0; i < members.Count; ++i)
            {
                all = Union(all, members[i].renderBounds);
                every[i] = i;
            }
            Node root = new Node();
            root.box = all;
            nodes.Add(root);
            leaves = 0;
            deepest = 0;
            Divide(0, 0, every);
        }

        private void Divide(int index, int depth, int[] candidates)
        {
            Node node = nodes[index];
            List<int> held = new List<int>();
            List<Float> densities = new List<Float>(), minima = new List<Float>(), means = new List<Float>();
            Float largest = 0, smallest = 0, smallestVolume = Infinity, finestCell = Infinity;
            for (int k = 0; k < candidates.Length; ++k)
            {
                AggregateMember member = members[candidates[k]];
                if (!Overlaps(node.box, member.renderBounds))
                {
                    continue;
                }
                Float density = member.MaxDensity(node.box);
                held.Add(candidates[k]);
                densities.Add(density);
                Float least = member.MinDensity(node.box);
                minima.Add(least);
                means.Add(std.min(density, std.max(least, member.MeanDensity(node.box))));
                largest += density * member.scalarExtinction;
                smallest += least * member.scalarExtinction;
                smallestVolume = std.min(smallestVolume, Length(member.renderBounds.Diagonal()));
                finestCell = std.min(finestCell, member.cellSize);
            }
            node.volumes = held.ToArray();
            node.maxDensity = densities.ToArray();
            node.minDensity = minima.ToArray();
            node.meanDensity = means.ToArray();
            node.maxExtinction = largest;
            node.minExtinction = smallest;
            deepest = Math.Max(deepest, depth);
            Float diagonal = Length(node.box.Diagonal());
            // The heuristic of section 6.8, and the forced division of a node larger than a volume it holds (section 6.11).
            // A node smaller than the cells that the volumes know their densities by is not divided: its children would be
            // told the same.
            bool divide = held.Count > 0 && depth < maxDepth && diagonal > finestCell &&
                          ((node.maxExtinction - node.minExtinction) * diagonal > threshold || diagonal > smallestVolume);
            if (!divide)
            {
                ++leaves;
                return;
            }
            node.firstChild = nodes.Count;
            Point3f centre = node.box.Lerp(new Point3f(0.5f, 0.5f, 0.5f));
            for (int child = 0; child < 8; ++child)
            {
                Node made = new Node();
                Point3f corner = node.box.Corner(child);
                made.box = new Bounds3f(corner, centre);
                nodes.Add(made);
            }
            for (int child = 0; child < 8; ++child)
            {
                Divide(node.firstChild + child, depth + 1, node.volumes);
            }
        }

        // The leaf that holds a point of the box of the root
        private int Leaf(Point3f p)
        {
            int index = 0;
            while (nodes[index].firstChild >= 0)
            {
                Node node = nodes[index];
                Point3f centre = node.box.Lerp(new Point3f(0.5f, 0.5f, 0.5f));
                // (Bounds3f.Corner: bit 0 is x, bit 1 is y, bit 2 is z, set for the upper side)
                int child = (p.x > centre.x ? 1 : 0) | (p.y > centre.y ? 2 : 0) | (p.z > centre.z ? 4 : 0);
                index = node.firstChild + child;
            }
            return index;
        }

        // Iterator Definition: the leaves that a ray crosses, in order, up to tMax (the direction of the ray has unit length).
        // Next() is the course's operator++ with finished(): it moves to the next interval and says whether there is one.
        public struct Iterator
        {
            internal Iterator(VolumeAggregate aggregate, Point3f o, Vector3f d, Float tMax)
            {
                this.aggregate = aggregate;
                this.o = o;
                this.d = d;
                node = null;
                start = end = 0;
                Float t0 = 0, t1 = 0;
                if (aggregate.nodes.Count == 0 || !aggregate.nodes[0].box.IntersectP(o, d, tMax, &t0, &t1))
                {
                    t = tEnd = 0;
                    nudge = 0;
                    return;
                }
                t = t0;
                tEnd = t1;
                nudge = 1e-5f * Length(aggregate.nodes[0].box.Diagonal());
            }

            public bool Next()
            {
                if (!(t < tEnd))
                {
                    return false;
                }
                Float step = std.min(nudge, 0.5f * (tEnd - t));
                node = aggregate.nodes[aggregate.Leaf(o + (t + step) * d)];
                Float t0 = 0, t1 = 0;
                Float leave = node.box.IntersectP(o, d, Infinity, &t0, &t1) ? t1 : t + 2 * step;
                if (!(leave > t + step))
                {
                    leave = t + 2 * step;
                }
                start = t;
                end = std.min(leave, tEnd);
                t = end;
                return true;
            }

            public Float Start() { return start; }
            public Float End() { return end; }
            public int NumVolumes() { return node.volumes.Length; }
            public int[] Volumes() { return node.volumes; }
            // The largest density of the k-th volume of the node over the node
            public Float MaxDensity(int k) { return node.maxDensity[k]; }
            // The smallest density of the k-th volume of the node over the node (zero where it is not known)
            public Float MinDensity(int k) { return node.minDensity[k]; }
            // The mean density of the k-th volume of the node over the node (between the two; zero where it is not known)
            public Float MeanDensity(int k) { return node.meanDensity[k]; }

            private VolumeAggregate aggregate;
            private Point3f o;
            private Vector3f d;
            private Float t, tEnd, nudge, start, end;
            private Node node;
        }

        public Iterator GetIterator(Point3f o, Vector3f d, Float tMax)
        {
            return new Iterator(this, o, d, tMax);
        }

        // The volumes of the leaf that holds a point; null outside the box of the aggregate
        public int[] VolumesAt(Point3f p)
        {
            if (nodes.Count == 0 || !Inside(p, nodes[0].box))
            {
                return null;
            }
            return nodes[Leaf(p)].volumes;
        }

        public AggregateMember Member(int index) { return members[index]; }
        public int MemberCount() { return members.Count; }
        public int NodeCount() { return nodes.Count; }
        public int LeafCount() { return leaves; }
        public int Depth() { return deepest; }

        private List<AggregateMember> members = new List<AggregateMember>();
        private List<Node> nodes = new List<Node>();
        private Float threshold;
        private int maxDepth, leaves, deepest;
    }

    // BoundedMedium Definition: a member of an aggregate as the integrators that do not know the aggregate see it. Nothing
    // outside of its bounds (a medium of pbrt-v4 leaves that to the ray that is cut to its box).
    public sealed unsafe class BoundedMedium : Medium, IMajorantMedium<RayMajorantIterator>
    {
        public BoundedMedium(AggregateMember member)
        {
            this.member = member;
            volumeIntegrator = member.medium.volumeIntegrator;
        }

        public override string ToString() { return StringPrintf("[ BoundedMedium medium: %s ]", member.medium); }

        public override bool IsEmissive() { return member.medium.IsEmissive(); }

        public override MediumProperties SamplePoint(Point3f p, SampledWavelengths lambda)
        {
            return SamplePoint(p, lambda, 0);
        }

        public override MediumProperties SamplePoint(Point3f p, SampledWavelengths lambda, Float time)
        {
            return SampleAt(p, new Vector3f(0, 0, 0), false, lambda, time);
        }

        // (not in pbrt-v4) With the direction of travel, for the media inside whose extinction depends on it
        public override MediumProperties SamplePoint(Point3f p, Vector3f w, SampledWavelengths lambda, Float time)
        {
            return SampleAt(p, w, true, lambda, time);
        }

        // directed: w is the direction of travel, and the media inside are asked with it
        private MediumProperties SampleAt(Point3f p, Vector3f w, bool directed, SampledWavelengths lambda, Float time)
        {
            MediumProperties mp = (directed ? member.medium.SamplePoint(p, w, lambda, time) : member.medium.SamplePoint(p, lambda, time));
            if (!member.Inside(p))
            {
                mp.sigma_a = new SampledSpectrum(0f);
                mp.sigma_s = new SampledSpectrum(0f);
                mp.Le = new SampledSpectrum(0f);
            }
            return mp;
        }

        public RayMajorantIterator SampleRay(Ray ray, Float tMax, SampledWavelengths lambda)
        {
            return SampleRay(ray, tMax, lambda, new ScratchBuffer());
        }

        public override RayMajorantIterator SampleRay(Ray ray, Float tMax, SampledWavelengths lambda, ScratchBuffer buf)
        {
            return member.medium.SampleRay(ray, tMax, lambda, buf);
        }

        private AggregateMember member;
    }

    // AggregateBase Definition: the octree of the volumes, their sum as one medium and the emission of them as one light; AggregateMedium (aggregatemedium.cs) is the medium that the scenes make
    public sealed unsafe class AggregateBase : Medium, IMajorantMedium<RayMajorantIterator>
    {
        public AggregateBase(Medium[] media, Float threshold, int maxDepth, FileLoc loc)
        {
            aggregate = new VolumeAggregate(threshold, maxDepth);
            Medium[] bounded = new Medium[media.Length];
            int[] ranks = new int[media.Length];
            for (int i = 0; i < media.Length; ++i)
            {
                AggregateMember member = new AggregateMember(media[i], loc);
                aggregate.Insert(member);
                bounded[i] = new BoundedMedium(member);
                emissive |= media[i].IsEmissive();
            }
            aggregate.Build();
            sum = new CompositeMedium(bounded, ranks);
        }

        public static AggregateBase Create(Medium[] media, ParameterDictionary parameters, FileLoc loc)
        {
            if (media.Length == 0)
            {
                ErrorExit(loc, "An \"aggregate\" medium needs \"string members\".");
            }
            Float threshold = parameters.GetOneFloat("threshold", 2);
            int maxDepth = parameters.GetOneInt("maxdepth", 6);
            if (!(threshold > 0) || maxDepth < 0 || maxDepth > 10)
            {
                ErrorExit(loc, "\"threshold\" must be positive and \"maxdepth\" between 0 and 10.");
            }
            return new AggregateBase(media, threshold, maxDepth, loc);
        }

        public override string ToString()
        {
            return StringPrintf("[ AggregateBase volumes: %d nodes: %d leaves: %d depth: %d ]", aggregate.MemberCount(), aggregate.NodeCount(),
                                aggregate.LeafCount(), aggregate.Depth());
        }

        public override bool IsEmissive() { return emissive; }

        public VolumeAggregate Aggregate() { return aggregate; }

        // The emission of the aggregate as one light (media_emission_light.cs): the box of its members in render space, and
        // over a box of it the sum of what the members say of their own
        public override bool EmissionRegion(out Bounds3f mediumBounds, out Transform renderFromMedium)
        {
            Bounds3f all = new Bounds3f();
            for (int i = 0; i < aggregate.MemberCount(); ++i)
            {
                all = Union(all, aggregate.Member(i).renderBounds);
            }
            mediumBounds = all;
            renderFromMedium = new Transform();
            emissionBounds = all;
            return aggregate.MemberCount() > 0;
        }

        public override Float EmissionBoundUnit(Bounds3f unitBox)
        {
            Bounds3f renderBox = new Bounds3f(emissionBounds.Lerp(unitBox.pMin), emissionBounds.Lerp(unitBox.pMax));
            Float sum = 0;
            for (int i = 0; i < aggregate.MemberCount(); ++i)
            {
                AggregateMember member = aggregate.Member(i);
                if (!member.medium.IsEmissive() || !Overlaps(renderBox, member.renderBounds))
                {
                    continue;
                }
                // The box in the unit cube of the member: the box of its corners there
                Bounds3f inMember = new Bounds3f();
                for (int corner = 0; corner < 8; ++corner)
                {
                    inMember = Union(inMember, (Point3f)member.mediumBounds.Offset(member.renderFromMedium.ApplyInverse(renderBox.Corner(corner))));
                }
                Bounds3f clipped = new Bounds3f(Max(inMember.pMin, new Point3f(0, 0, 0)), Min(inMember.pMax, new Point3f(1, 1, 1)));
                if (clipped.pMin.x > clipped.pMax.x || clipped.pMin.y > clipped.pMax.y || clipped.pMin.z > clipped.pMax.z)
                {
                    continue;
                }
                sum += std.max<Float>(0, member.medium.EmissionBoundUnit(clipped));
            }
            return sum;
        }

        private Bounds3f emissionBounds;

        public override MediumProperties SamplePoint(Point3f p, SampledWavelengths lambda)
        {
            return sum.SamplePoint(p, lambda, 0);
        }

        public override MediumProperties SamplePoint(Point3f p, SampledWavelengths lambda, Float time)
        {
            return sum.SamplePoint(p, lambda, time);
        }

        // (not in pbrt-v4) With the direction of travel, for the media inside whose extinction depends on it
        public override MediumProperties SamplePoint(Point3f p, Vector3f w, SampledWavelengths lambda, Float time)
        {
            return sum.SamplePoint(p, w, lambda, time);
        }

        public RayMajorantIterator SampleRay(Ray ray, Float tMax, SampledWavelengths lambda)
        {
            return SampleRay(ray, tMax, lambda, new ScratchBuffer());
        }

        public override RayMajorantIterator SampleRay(Ray ray, Float tMax, SampledWavelengths lambda, ScratchBuffer buf)
        {
            return sum.SampleRay(ray, tMax, lambda, buf);
        }

        private VolumeAggregate aggregate;
        private CompositeMedium sum;
        private bool emissive;
    }
}
