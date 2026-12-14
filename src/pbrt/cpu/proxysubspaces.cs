// (not in pbrt-v4) cpu/proxysubspaces.cs
//
// The subspaces of proxy tracing (Su, Li, Yin, Zhang, Li: "Proxy Tracing: Unbiased Reciprocal Estimation for Optimized Sampling in BDPT",
// arXiv 2503.23412) and the classification function of SPCBPT (Su, Li, Wang, ACM TOG 41(4) 2022, Sec. 6.4 and 7.2): the subspace of a point is the one of
// its closest centroid under the distance
//   d = d_s^2 + sigma_s^2 (1 - cos theta_n) + k_d sigma_s^2 (1 - cos theta_d)          (Eq. 18)
// (d_s the distance of the positions, theta_n the angle of the normals, theta_d that of the incident directions, sigma_s^2 the largest variance of the
// positions along an axis), and the centroid search is replaced by a decision tree that is grown to fit the centroid labels of a set of points: a node is
// split when less than 99% of its points have the label of the node, on an attribute that is chosen at random, at the center of the bounds of the
// points that are in the node.
// Since 1 - cos theta = |a - b|^2 / 2 for unit vectors, d is the squared distance of the features
//   (p, n sigma_s / sqrt(2), w sigma_s sqrt(k_d / 2)),
// with the third part left out for a point that has no incident direction in its subspace.

using System;
using System.Collections.Generic;

namespace pbrt
{
    public sealed class ProxyDecisionTree
    {
        // The number of the features that a point has: its position and normal (6), or these and its incident direction (9)
        public readonly int featureCount;
        // The scale sigma_s of Eq. 18 and the weight k_d of the incident direction
        public readonly float sigma;
        public readonly float directionWeight;
        // The number of subspaces
        public int subspaceCount;

        // The nodes: an inner node has the dimension and the value of its split and two children; a leaf has the label of its subspace
        int[] splitDimension;
        float[] splitValue;
        int[] childLow;
        int[] childHigh;
        int[] nodeLabel;
        int nodeCount;
        // The subspace of each label of the centroids that a leaf has (-1: no leaf has it)
        int[] labelToSubspace;

        ProxyDecisionTree(int featureCount, float sigma, float directionWeight)
        {
            this.featureCount = featureCount;
            this.sigma = sigma;
            this.directionWeight = directionWeight;
        }

        // The features of a point (result has featureCount elements); wi is the unit vector of the incident direction and is not used if there are 6 features
        public static void Features(int featureCount, float sigma, float directionWeight, Point3f p, Normal3f n, Vector3f wi, float[] result)
        {
            float normalScale = sigma / (float)Math.Sqrt(2.0);
            result[0] = p.x;
            result[1] = p.y;
            result[2] = p.z;
            result[3] = n.x * normalScale;
            result[4] = n.y * normalScale;
            result[5] = n.z * normalScale;
            if (featureCount > 6)
            {
                float directionScale = sigma * (float)Math.Sqrt(directionWeight / 2.0);
                result[6] = wi.x * directionScale;
                result[7] = wi.y * directionScale;
                result[8] = wi.z * directionScale;
            }
        }

        public int Classify(Point3f p, Normal3f n, Vector3f wi)
        {
            float[] features = new float[featureCount];
            Features(featureCount, sigma, directionWeight, p, n, wi, features);
            return Classify(features);
        }

        public int Classify(float[] features)
        {
            int node = 0;
            while (nodeLabel[node] < 0)
            {
                node = features[splitDimension[node]] < splitValue[node] ? childLow[node] : childHigh[node];
            }
            return labelToSubspace[nodeLabel[node]];
        }

        // The label of the closest centroid (the squared distance of the features is d of Eq. 17)
        public static int NearestCentroid(float[][] centroids, float[] features)
        {
            int best = 0;
            float bestDistance = float.MaxValue;
            for (int c = 0; c < centroids.Length; ++c)
            {
                float distance = 0;
                for (int d = 0; d < features.Length; ++d)
                {
                    float difference = features[d] - centroids[c][d];
                    distance += difference * difference;
                }
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    best = c;
                }
            }
            return best;
        }

        // The scale sigma_s of Eq. 18: the square root of the largest variance of the positions along an axis
        public static float SpatialScale(IList<Point3f> positions)
        {
            double meanX = 0, meanY = 0, meanZ = 0;
            foreach (Point3f p in positions)
            {
                meanX += p.x;
                meanY += p.y;
                meanZ += p.z;
            }
            meanX /= positions.Count;
            meanY /= positions.Count;
            meanZ /= positions.Count;
            double vx = 0, vy = 0, vz = 0;
            foreach (Point3f p in positions)
            {
                vx += (p.x - meanX) * (p.x - meanX);
                vy += (p.y - meanY) * (p.y - meanY);
                vz += (p.z - meanZ) * (p.z - meanZ);
            }
            return Math.Max(1e-3f, (float)Math.Sqrt(Math.Max(vx, Math.Max(vy, vz)) / positions.Count));
        }

        // The tree for the points (their features are in samples[i], made by Features with the same scales) that the centroids label
        // (labels[i] is the label of the closest centroid of the point i, of labelCount labels).
        public static ProxyDecisionTree Build(int featureCount, float sigma, float directionWeight, float[][] samples, int[] labels, int labelCount, int seed)
        {
            ProxyDecisionTree tree = new ProxyDecisionTree(featureCount, sigma, directionWeight);
            List<int> dimensions = new List<int>();
            List<float> values = new List<float>();
            List<int> lows = new List<int>();
            List<int> highs = new List<int>();
            List<int> nodeLabels = new List<int>();
            Random random = new Random(seed);
            // a work item: the node, its points, its depth and the label of its parent
            Stack<(int node, List<int> members, int depth, int parentLabel)> stack = new Stack<(int, List<int>, int, int)>();
            List<int> all = new List<int>(samples.Length);
            for (int i = 0; i < samples.Length; ++i)
            {
                all.Add(i);
            }
            dimensions.Add(0);
            values.Add(0);
            lows.Add(0);
            highs.Add(0);
            nodeLabels.Add(0);
            stack.Push((0, all, 0, 0));
            int[] histogram = new int[labelCount];
            int[] order = new int[featureCount];
            while (stack.Count > 0)
            {
                (int node, List<int> members, int depth, int parentLabel) = stack.Pop();
                int label = parentLabel;
                int labelTotal = 0;
                if (members.Count > 0)
                {
                    Array.Clear(histogram, 0, histogram.Length);
                    for (int i = 0; i < members.Count; ++i)
                    {
                        ++histogram[labels[members[i]]];
                    }
                    label = 0;
                    for (int l = 1; l < labelCount; ++l)
                    {
                        if (histogram[l] > histogram[label])
                        {
                            label = l;
                        }
                    }
                    labelTotal = histogram[label];
                }
                bool split = members.Count > 0 && labelTotal < 0.99 * members.Count && depth < 64;
                int chosen = -1;
                float center = 0;
                if (split)
                {
                    // an attribute chosen at random (one that has no spread among the points of the node is left)
                    for (int d = 0; d < featureCount; ++d)
                    {
                        order[d] = d;
                    }
                    for (int d = featureCount - 1; d > 0; --d)
                    {
                        int other = random.Next(d + 1);
                        int swap = order[d];
                        order[d] = order[other];
                        order[other] = swap;
                    }
                    for (int o = 0; o < featureCount && chosen < 0; ++o)
                    {
                        int d = order[o];
                        float lo = float.MaxValue;
                        float hi = float.MinValue;
                        for (int i = 0; i < members.Count; ++i)
                        {
                            float v = samples[members[i]][d];
                            lo = Math.Min(lo, v);
                            hi = Math.Max(hi, v);
                        }
                        float middle = 0.5f * (lo + hi);
                        if (hi > lo && middle > lo)
                        {
                            chosen = d;
                            center = middle;
                        }
                    }
                }
                if (chosen < 0)
                {
                    nodeLabels[node] = label;
                    continue;
                }
                List<int> low = new List<int>();
                List<int> high = new List<int>();
                for (int i = 0; i < members.Count; ++i)
                {
                    if (samples[members[i]][chosen] < center)
                    {
                        low.Add(members[i]);
                    }
                    else
                    {
                        high.Add(members[i]);
                    }
                }
                int lowNode = dimensions.Count;
                int highNode = lowNode + 1;
                for (int c = 0; c < 2; ++c)
                {
                    dimensions.Add(0);
                    values.Add(0);
                    lows.Add(0);
                    highs.Add(0);
                    nodeLabels.Add(0);
                }
                dimensions[node] = chosen;
                values[node] = center;
                lows[node] = lowNode;
                highs[node] = highNode;
                nodeLabels[node] = -1;
                stack.Push((lowNode, low, depth + 1, label));
                stack.Push((highNode, high, depth + 1, label));
            }
            tree.splitDimension = dimensions.ToArray();
            tree.splitValue = values.ToArray();
            tree.childLow = lows.ToArray();
            tree.childHigh = highs.ToArray();
            tree.nodeLabel = nodeLabels.ToArray();
            tree.nodeCount = tree.nodeLabel.Length;
            // the subspaces are the labels that a leaf has, numbered in the order of the labels
            bool[] used = new bool[labelCount];
            for (int n = 0; n < tree.nodeCount; ++n)
            {
                if (tree.nodeLabel[n] >= 0)
                {
                    used[tree.nodeLabel[n]] = true;
                }
            }
            tree.labelToSubspace = new int[labelCount];
            int count = 0;
            for (int l = 0; l < labelCount; ++l)
            {
                tree.labelToSubspace[l] = used[l] ? count++ : -1;
            }
            tree.subspaceCount = count;
            return tree;
        }
    }
}
