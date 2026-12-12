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

        [TEST("ProxyTracing", "KdTreeSubspaces")]
        public static void ProxyTracing_KdTreeSubspaces()
        {
            Random random = new Random(7);
            int count = 2000;
            float[][] points = new float[count][];
            for (int i = 0; i < count; ++i)
            {
                points[i] = new float[ProxyKdTree.FeatureCount];
                // two clusters of points that are far apart
                float offset = i % 2 == 0 ? 0 : 100;
                for (int d = 0; d < 3; ++d)
                {
                    points[i][d] = offset + (float)random.NextDouble();
                }
            }
            ProxyKdTree tree = ProxyKdTree.Build(points, 1, 16, 8);
            EXPECT_GE(tree.leafCount, 2);
            EXPECT_LE(tree.leafCount, 16);
            int[] sizes = new int[tree.leafCount];
            for (int i = 0; i < count; ++i)
            {
                int leaf = tree.Classify(points[i]);
                EXPECT_GE(leaf, 0);
                EXPECT_LT(leaf, tree.leafCount);
                ++sizes[leaf];
            }
            foreach (int size in sizes)
            {
                EXPECT_GE(size, 8);
            }
            // the points of the two clusters are never in one subspace
            EXPECT_NE(tree.Classify(points[0]), tree.Classify(points[1]));
        }
    }
}
