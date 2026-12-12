// (not in pbrt-v4) cpu/proxykdtree.cs
//
// The subspaces of proxy tracing (Su, Li, Yin, Zhang, Li: "Proxy Tracing: Unbiased Reciprocal Estimation for Optimized Sampling in BDPT",
// arXiv 2503.23412): a partition of the surface points by their position and normal. The leaves of a tree that splits a sample of points at the
// median of the feature with the widest spread are the subspaces; a point of the scene is in the subspace of the leaf that the tree sends it to.
// The features of a point are its position and its normal scaled by the spread of the positions (the distance of SPCBPT, Su, Li, Wang, ACM TOG
// 41(4) 2022, with its direction term left out).

using System;
using System.Collections.Generic;

namespace pbrt
{
    public sealed class ProxyKdTree
    {
        public const int FeatureCount = 6;

        // The nodes: an inner node has the dimension and the value of its split and two children; a leaf has the index of its subspace
        int[] splitDimension;
        float[] splitValue;
        int[] childLow;
        int[] childHigh;
        int[] leafIndex;
        int nodeCount;
        public int leafCount;
        // The scale of the normal in the features
        public float normalScale;

        public static void Features(Point3f p, Normal3f n, float normalScale, float[] result)
        {
            result[0] = p.x;
            result[1] = p.y;
            result[2] = p.z;
            result[3] = n.x * normalScale;
            result[4] = n.y * normalScale;
            result[5] = n.z * normalScale;
        }

        public int Classify(Point3f p, Normal3f n)
        {
            float[] features = new float[FeatureCount];
            Features(p, n, normalScale, features);
            return Classify(features);
        }

        public int Classify(float[] features)
        {
            int node = 0;
            while (leafIndex[node] < 0)
            {
                node = features[splitDimension[node]] < splitValue[node] ? childLow[node] : childHigh[node];
            }
            return leafIndex[node];
        }

        sealed class Cell
        {
            public int node;
            public List<int> members;
            public bool final;
        }

        // The tree for the points (their features are in points[i], scaled with normalScale), with at most maxLeaves leaves of minLeafSize points or more
        public static ProxyKdTree Build(float[][] points, float normalScale, int maxLeaves, int minLeafSize)
        {
            ProxyKdTree tree = new ProxyKdTree();
            tree.normalScale = normalScale;
            int capacity = 2 * Math.Max(1, maxLeaves) + 1;
            tree.splitDimension = new int[capacity];
            tree.splitValue = new float[capacity];
            tree.childLow = new int[capacity];
            tree.childHigh = new int[capacity];
            tree.leafIndex = new int[capacity];
            tree.nodeCount = 1;
            tree.leafIndex[0] = 0;
            List<int> all = new List<int>(points.Length);
            for (int i = 0; i < points.Length; ++i)
            {
                all.Add(i);
            }
            List<Cell> cells = new List<Cell>();
            cells.Add(new Cell { node = 0, members = all });
            // The cell with the most points splits first, until there are enough leaves or no cell can split
            while (cells.Count < maxLeaves)
            {
                int best = -1;
                for (int c = 0; c < cells.Count; ++c)
                {
                    if (!cells[c].final && cells[c].members.Count >= 2 * minLeafSize && (best < 0 || cells[c].members.Count > cells[best].members.Count))
                    {
                        best = c;
                    }
                }
                if (best < 0)
                {
                    break;
                }
                Cell cell = cells[best];
                int dimension = WidestDimension(points, cell.members);
                cell.members.Sort((int a, int b) => points[a][dimension].CompareTo(points[b][dimension]));
                int half = cell.members.Count / 2;
                float value = 0.5f * (points[cell.members[half - 1]][dimension] + points[cell.members[half]][dimension]);
                List<int> low = new List<int>();
                List<int> high = new List<int>();
                for (int i = 0; i < cell.members.Count; ++i)
                {
                    if (points[cell.members[i]][dimension] < value)
                    {
                        low.Add(cell.members[i]);
                    }
                    else
                    {
                        high.Add(cell.members[i]);
                    }
                }
                if (low.Count < minLeafSize || high.Count < minLeafSize)
                {
                    // the points of the cell are equal along its widest dimension: it stays a leaf
                    cell.final = true;
                    continue;
                }
                int lowNode = tree.nodeCount++;
                int highNode = tree.nodeCount++;
                tree.splitDimension[cell.node] = dimension;
                tree.splitValue[cell.node] = value;
                tree.childLow[cell.node] = lowNode;
                tree.childHigh[cell.node] = highNode;
                tree.leafIndex[cell.node] = -1;
                tree.leafIndex[lowNode] = 0;
                tree.leafIndex[highNode] = 0;
                cells.RemoveAt(best);
                cells.Add(new Cell { node = lowNode, members = low });
                cells.Add(new Cell { node = highNode, members = high });
            }
            // the leaves are numbered in the order of their cells
            for (int c = 0; c < cells.Count; ++c)
            {
                tree.leafIndex[cells[c].node] = c;
            }
            tree.leafCount = cells.Count;
            return tree;
        }

        static int WidestDimension(float[][] points, List<int> members)
        {
            int best = 0;
            float bestSpread = -1;
            for (int d = 0; d < FeatureCount; ++d)
            {
                float lo = float.MaxValue;
                float hi = float.MinValue;
                for (int i = 0; i < members.Count; ++i)
                {
                    float v = points[members[i]][d];
                    lo = Math.Min(lo, v);
                    hi = Math.Max(hi, v);
                }
                if (hi - lo > bestSpread)
                {
                    bestSpread = hi - lo;
                    best = d;
                }
            }
            return best;
        }
    }
}
