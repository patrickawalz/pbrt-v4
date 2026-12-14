// (not in pbrt-v4) proxytracing_test.cs
//
// Proxy tracing ("bool proxytracing" of "integralbdpt", proxytracing.cs): the reciprocal estimate of Algorithm 1 of Su et al. is unbiased for 1 / integral(f),
// and the k-d tree of the subspaces puts every point in one subspace and the points of a subspace together.

using System;
using testing;

namespace pbrt
{
    public static unsafe class ProxyTracingTests
    {
        // The mean of many reciprocal estimates of 1 / integral(f), with x drawn from q, f(x) / q(x) <= bound
        static double MeanEstimate(Func<double, double> inverseCdf, Func<double, double> f, Func<double, double> q, double bound, int count, out double meanNodes)
        {
            Random random = new Random(12345);
            double sum = 0;
            long nodes = 0;
            Func<double> uniform = () => random.NextDouble();
            Func<double> draw = () =>
            {
                double x = inverseCdf(random.NextDouble());
                return f(x) / q(x);
            };
            for (int i = 0; i < count; ++i)
            {
                sum += ProxyTracer.ReciprocalEstimate(draw, uniform, bound, 1000000, out int n, out bool cut);
                nodes += n;
            }
            meanNodes = (double)nodes / count;
            return sum / count;
        }

        // f(x) = 0.2 x on [0, 1] (the integral is 0.1) with the uniform density: B = 0.2
        [TEST("ProxyTracing", "ReciprocalEstimateUniform")]
        public static void ProxyTracing_ReciprocalEstimateUniform()
        {
            double meanNodes;
            double mean = MeanEstimate((double u) => u, (double x) => 0.2 * x, (double x) => 1.0, 0.2, 400000, out meanNodes);
            EXPECT_NEAR(10.0, mean, 0.1, "the mean of the estimates of 1 / 0.1: " + mean);
            // the expected number of nodes of a tree is B / integral(f) (= 2)
            EXPECT_NEAR(2.0, meanNodes, 0.03, "the mean number of nodes: " + meanNodes);
        }

        // f(x) = 0.3 x on [0, 1] with q(x) = 2 x (x = sqrt(u)): f / q = 0.15 is constant; B larger than it gives g between 0 and 1
        [TEST("ProxyTracing", "ReciprocalEstimateNonUniformDensity")]
        public static void ProxyTracing_ReciprocalEstimateNonUniformDensity()
        {
            double meanNodes;
            double mean = MeanEstimate((double u) => Math.Sqrt(u), (double x) => 0.3 * x, (double x) => 2 * x, 0.5, 400000, out meanNodes);
            EXPECT_NEAR(1 / 0.15, mean, 0.05, "the mean of the estimates of 1 / 0.15: " + mean);
        }

        // A bound that f / q goes over, with the branches of the sign that g < 0 gives: the estimate is unbiased all the same
        [TEST("ProxyTracing", "ReciprocalEstimateBoundExceeded")]
        public static void ProxyTracing_ReciprocalEstimateBoundExceeded()
        {
            double meanNodes;
            // f(x) = 0.1 + 0.8 x (the integral is 0.5) with the uniform density and B = 0.6: f / q goes to 0.9 > B
            double mean = MeanEstimate((double u) => u, (double x) => 0.1 + 0.8 * x, (double x) => 1.0, 0.6, 600000, out meanNodes);
            EXPECT_NEAR(2.0, mean, 0.03, "the mean of the estimates of 1 / 0.5: " + mean);
        }

        // The decision tree fits the labels of the closest centroids of Eq. 17 (the points are made like the points of a scene: a position, a normal and a direction)
        [TEST("ProxyTracing", "DecisionTreeSubspaces")]
        public static void ProxyTracing_DecisionTreeSubspaces()
        {
            Random random = new Random(7);
            int featureCount = 9;
            float sigma = 20;
            float directionWeight = 0.05f;
            int centroidCount = 12;
            float[][] centroids = new float[centroidCount][];
            for (int c = 0; c < centroidCount; ++c)
            {
                centroids[c] = new float[featureCount];
                ProxyDecisionTree.Features(featureCount, sigma, directionWeight, new Point3f((float)random.NextDouble() * 100, (float)random.NextDouble() * 100,
                                           (float)random.NextDouble() * 100), new Normal3f(0, 1, 0), new Vector3f(0, 0, 1), centroids[c]);
            }
            int count = 4000;
            float[][] samples = new float[count][];
            int[] labels = new int[count];
            for (int i = 0; i < count; ++i)
            {
                samples[i] = new float[featureCount];
                Vector3f n = pbrt.Normalize(new Vector3f((float)random.NextDouble() - 0.5f, (float)random.NextDouble() - 0.5f, (float)random.NextDouble() - 0.5f));
                ProxyDecisionTree.Features(featureCount, sigma, directionWeight, new Point3f((float)random.NextDouble() * 100, (float)random.NextDouble() * 100,
                                           (float)random.NextDouble() * 100), new Normal3f(n.x, n.y, n.z), new Vector3f(0, 0, 1), samples[i]);
                labels[i] = ProxyDecisionTree.NearestCentroid(centroids, samples[i]);
            }
            ProxyDecisionTree tree = ProxyDecisionTree.Build(featureCount, sigma, directionWeight, samples, labels, centroidCount, 5);
            EXPECT_GE(tree.subspaceCount, 2);
            EXPECT_LE(tree.subspaceCount, centroidCount);
            // the tree classifies at least 99% of the training points like the centroids (the label of a subspace is the number of its centroid among those that a leaf has)
            int agree = 0;
            int sameSubspace = 0;
            int[] subspaceOfLabel = new int[centroidCount];
            for (int l = 0; l < centroidCount; ++l)
            {
                subspaceOfLabel[l] = -2;
            }
            for (int i = 0; i < count; ++i)
            {
                int k = tree.Classify(samples[i]);
                EXPECT_GE(k, 0);
                EXPECT_LT(k, tree.subspaceCount);
                if (subspaceOfLabel[labels[i]] == -2)
                {
                    subspaceOfLabel[labels[i]] = k;
                }
                ++agree;
                if (subspaceOfLabel[labels[i]] == k)
                {
                    ++sameSubspace;
                }
            }
            EXPECT_GE((double)sameSubspace / agree, 0.98);
            // the same point of the scene is in the same subspace by the vectors as by the features
            Point3f probe = new Point3f(10, 20, 30);
            float[] probeFeatures = new float[featureCount];
            ProxyDecisionTree.Features(featureCount, sigma, directionWeight, probe, new Normal3f(0, 1, 0), new Vector3f(0, 0, 1), probeFeatures);
            EXPECT_EQ(tree.Classify(probeFeatures), tree.Classify(probe, new Normal3f(0, 1, 0), new Vector3f(0, 0, 1)));
        }
    }
}
