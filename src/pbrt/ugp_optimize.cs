// Unified Gaussian Primitives (Zhou, Wu, Yan, TOG 2026), Sections 7.2 and 8: differentiating the free-flight probability of a Gaussian along a ray, the
// transmittance optimisation of a converted model and the radiance field reconstruction. Not in the release (the README says so): written from the text of the paper.
// Where the text leaves a value open the choice is documented at that place.
//
// The probability that a ray is stopped by a Gaussian over [t0, t1] is the half of the integral of its density (UgpGaussian.StopProbability): I_k of the paper,
// Equation 10. Its derivative with respect to the parameters of the Gaussian is taken with t0 and t1 held fixed, as the paper differentiates
// I_k(t_k^-, min(t_k^+, t_sat)) (Equations 18 and 20): the range is that of the bounding ellipsoid, where the density has fallen to the cutoff.

using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace pbrt
{
    // UgpParameters Definition: the parameters of a Gaussian that are optimised. The rotation is a quaternion that is not normalised while it is optimised.
    public struct UgpParameters
    {
        public UgpVector mu;
        public double qw, qx, qy, qz;
        public UgpVector scale;
        public double magnitude;

        // The number of the derivatives: mu (3), quaternion (4), scale (3), magnitude (1)
        public const int Count = 11;

        // The rotation of the quaternion and the derivatives of it with respect to the four components (null if not wanted)
        public UgpMatrix Rotation(UgpMatrix[] derivatives)
        {
            double n = qw * qw + qx * qx + qy * qy + qz * qz;
            double w = qw, x = qx, y = qy, z = qz;
            double[] numerator =
            {
                n - 2 * (y * y + z * z), 2 * (x * y - w * z), 2 * (x * z + w * y),
                2 * (x * y + w * z), n - 2 * (x * x + z * z), 2 * (y * z - w * x),
                2 * (x * z - w * y), 2 * (y * z + w * x), n - 2 * (x * x + y * y)
            };
            UgpMatrix r = new UgpMatrix();
            r.m00 = numerator[0] / n; r.m01 = numerator[1] / n; r.m02 = numerator[2] / n;
            r.m10 = numerator[3] / n; r.m11 = numerator[4] / n; r.m12 = numerator[5] / n;
            r.m20 = numerator[6] / n; r.m21 = numerator[7] / n; r.m22 = numerator[8] / n;
            if (derivatives != null)
            {
                // the derivative of a numerator over n: (d numerator - R_ij dn) / n, and dn / dq_k = 2 q_k
                double[][] dNumerator = new double[4][];
                // w
                dNumerator[0] = new double[] { 2 * w, -2 * z, 2 * y, 2 * z, 2 * w, -2 * x, -2 * y, 2 * x, 2 * w };
                // x
                dNumerator[1] = new double[] { 2 * x, 2 * y, 2 * z, 2 * y, 2 * x - 4 * x, -2 * w, 2 * z, 2 * w, 2 * x - 4 * x };
                // y
                dNumerator[2] = new double[] { 2 * y - 4 * y, 2 * x, 2 * w, 2 * x, 2 * y, 2 * z, -2 * w, 2 * z, 2 * y - 4 * y };
                // z
                dNumerator[3] = new double[] { 2 * z - 4 * z, -2 * w, 2 * x, 2 * w, 2 * z - 4 * z, 2 * y, 2 * x, 2 * y, 2 * z };
                double[] q = { w, x, y, z };
                double[] entries = { r.m00, r.m01, r.m02, r.m10, r.m11, r.m12, r.m20, r.m21, r.m22 };
                for (int k = 0; k < 4; ++k)
                {
                    double[] d = new double[9];
                    for (int e = 0; e < 9; ++e)
                    {
                        d[e] = (dNumerator[k][e] - entries[e] * 2.0 * q[k]) / n;
                    }
                    UgpMatrix m = new UgpMatrix();
                    m.m00 = d[0]; m.m01 = d[1]; m.m02 = d[2];
                    m.m10 = d[3]; m.m11 = d[4]; m.m12 = d[5];
                    m.m20 = d[6]; m.m21 = d[7]; m.m22 = d[8];
                    derivatives[k] = m;
                }
            }
            return r;
        }

        public static UgpParameters FromGaussian(UgpGaussian gaussian)
        {
            UgpParameters p = new UgpParameters();
            p.mu = gaussian.mu;
            p.qw = gaussian.quaternion.w;
            p.qx = gaussian.quaternion.x;
            p.qy = gaussian.quaternion.y;
            p.qz = gaussian.quaternion.z;
            p.scale = gaussian.scale;
            p.magnitude = gaussian.intensityScale;
            return p;
        }

        public UgpGaussian ToGaussian()
        {
            return new UgpGaussian(mu, new UgpQuaternion(qw, qx, qy, qz).Normalized(), scale, magnitude, UgpAlpha.Raw);
        }

        // The stop probability of the ray over [t0, t1] and its derivatives with respect to the parameters (gradient: the Count values of the layout above, or null)
        public double StopProbability(UgpVector origin, UgpVector direction, double t0, double t1, double[] gradient)
        {
            UgpMatrix[] dR = gradient != null ? new UgpMatrix[4] : null;
            UgpMatrix r = Rotation(dR);
            UgpMatrix a = UgpMatrix.FromRows(r.Column(0) / scale.x, r.Column(1) / scale.y, r.Column(2) / scale.z);
            UgpVector x = origin - mu;
            UgpVector p = a * x;
            UgpVector w = a * direction;
            double ww = w.Dot(w);
            double b = w.Dot(p);
            double tStar = -b / ww;
            double perpendicularSquared = p.Dot(p) - b * b / ww;
            double e = Math.Exp(-0.5 * perpendicularSquared);
            double u0 = t0 - tStar, u1 = t1 - tStar;
            double h0 = Math.Exp(-0.5 * ww * u0 * u0), h1 = Math.Exp(-0.5 * ww * u1 * u1);
            double rootHalfA = Math.Sqrt(0.5 * ww);
            double h = Math.Sqrt(Math.PI / (2.0 * ww)) * (UgpMath.Erf(rootHalfA * u1) - UgpMath.Erf(rootHalfA * u0));
            double f = e * h;
            double k = 0.06349363593424097 / (scale.x * scale.y * scale.z);
            double probability = 0.5 * magnitude * k * f;
            if (gradient == null)
            {
                return probability;
            }
            double h1Moment = (h0 - h1) / ww;
            double h2Moment = (h + u0 * h0 - u1 * h1) / ww;
            double e1 = e * (h1Moment + tStar * h);
            double e2 = e * (h2Moment + 2.0 * tStar * h1Moment + tStar * tStar * h);
            UgpVector u = p * f + w * e1;
            UgpVector v = p * e1 + w * e2;
            // dF = -(u . dp + v . dw), p = A x, w = A d, x = o - mu
            double half = 0.5 * magnitude * k;
            UgpVector dMu = a.Transposed() * u;
            double[] sc = { scale.x, scale.y, scale.z };
            double[] dScale = new double[3];
            // G_A[i][j] = -(u_i x_j + v_i d_j)
            double[,] ga = new double[3, 3];
            for (int i = 0; i < 3; ++i)
            {
                for (int j = 0; j < 3; ++j)
                {
                    ga[i, j] = -(u[i] * x[j] + v[i] * direction[j]);
                }
            }
            // A_ij = R_ji / s_i
            double[,] dFdR = new double[3, 3];
            for (int i = 0; i < 3; ++i)
            {
                double sum = 0.0;
                for (int j = 0; j < 3; ++j)
                {
                    sum += ga[i, j] * (-r[j, i] / (sc[i] * sc[i]));
                    dFdR[j, i] = ga[i, j] / sc[i];
                }
                dScale[i] = half * (sum - f / sc[i]);
            }
            gradient[0] = half * dMu.x;
            gradient[1] = half * dMu.y;
            gradient[2] = half * dMu.z;
            for (int q = 0; q < 4; ++q)
            {
                double sum = 0.0;
                for (int j = 0; j < 3; ++j)
                {
                    for (int l = 0; l < 3; ++l)
                    {
                        sum += dFdR[j, l] * dR[q][j, l];
                    }
                }
                gradient[3 + q] = half * sum;
            }
            gradient[7] = dScale[0];
            gradient[8] = dScale[1];
            gradient[9] = dScale[2];
            gradient[10] = magnitude != 0.0 ? probability / magnitude : 0.5 * k * f;
            return probability;
        }
    }

    // UgpCamera Definition: a pinhole camera (the NeRF convention: it looks along -z with y up, cameraToWorld is the transform of the pose)
    public sealed class UgpCamera
    {
        public UgpMatrix rotation;
        public UgpVector position;
        public int width, height;
        public double focalPixels;

        public UgpCamera(UgpMatrix rotation, UgpVector position, int width, int height, double horizontalFieldOfView)
        {
            this.rotation = rotation;
            this.position = position;
            this.width = width;
            this.height = height;
            focalPixels = 0.5 * width / Math.Tan(0.5 * horizontalFieldOfView);
        }

        // The ray through the point (x, y) of the image in pixels (x to the right, y down)
        public UgpRay Ray(double x, double y)
        {
            UgpVector local = new UgpVector((x - 0.5 * width) / focalPixels, -(y - 0.5 * height) / focalPixels, -1.0).Normalized();
            return new UgpRay(position, rotation * local, 0.0, 1e30);
        }

        // The point of the image that a world point projects to (false if it is behind the camera)
        public bool Project(UgpVector world, out double x, out double y, out double depth)
        {
            UgpVector local = rotation.Transposed() * (world - position);
            depth = -local.z;
            x = y = 0.0;
            if (depth <= 1e-12)
            {
                return false;
            }
            x = focalPixels * local.x / depth + 0.5 * width;
            y = -focalPixels * local.y / depth + 0.5 * height;
            return true;
        }

        public static UgpCamera LookAt(UgpVector position, UgpVector target, UgpVector up, int width, int height, double fieldOfView)
        {
            UgpVector back = (position - target).Normalized();
            UgpVector right = up.Cross(back).Normalized();
            UgpVector trueUp = back.Cross(right);
            return new UgpCamera(UgpMatrix.FromColumns(right, trueUp, back), position, width, height, fieldOfView);
        }
    }

    // UgpAdam Definition: the Adam optimiser (Kingma and Ba 2014) of an array of parameters with a learning rate for each
    public sealed class UgpAdam
    {
        private readonly double[] first, second;
        private int step;
        private readonly double beta1, beta2, epsilon;

        public UgpAdam(int count, double beta1 = 0.9, double beta2 = 0.999, double epsilon = 1e-15)
        {
            first = new double[count];
            second = new double[count];
            this.beta1 = beta1;
            this.beta2 = beta2;
            this.epsilon = epsilon;
        }

        public void Step(double[] parameters, double[] gradient, double[] learningRate)
        {
            ++step;
            double correction1 = 1.0 - Math.Pow(beta1, step), correction2 = 1.0 - Math.Pow(beta2, step);
            for (int i = 0; i < parameters.Length; ++i)
            {
                first[i] = beta1 * first[i] + (1.0 - beta1) * gradient[i];
                second[i] = beta2 * second[i] + (1.0 - beta2) * gradient[i] * gradient[i];
                parameters[i] -= learningRate[i] * (first[i] / correction1) / (Math.Sqrt(second[i] / correction2) + epsilon);
            }
        }
    }

    // UgpHit Definition: a Gaussian that a ray meets with the range and the probability that it stops the ray there
    public struct UgpHit
    {
        public int primitive;
        public double t0, t1, probability;
    }

    // UgpDifferentiableScene Definition: the Gaussians of a model as parameters, and the traversal that finds what a ray meets
    public sealed class UgpModel
    {
        // UgpParameters.Count + 3 values of a Gaussian: the parameters, then the emission (the radiance of Section 8)
        public const int Stride = UgpParameters.Count + 3;
        public double[] values;
        public int count;

        public UgpModel(UgpAsset asset)
        {
            count = asset.Count;
            values = new double[count * Stride];
            for (int i = 0; i < count; ++i)
            {
                SetParameters(i, UgpParameters.FromGaussian(asset.gaussians[i]));
                UgpVector emission = asset.materials[i].closure.emissive;
                values[i * Stride + 11] = emission.x;
                values[i * Stride + 12] = emission.y;
                values[i * Stride + 13] = emission.z;
            }
        }

        public UgpParameters Parameters(int i)
        {
            int o = i * Stride;
            UgpParameters p = new UgpParameters();
            p.mu = new UgpVector(values[o], values[o + 1], values[o + 2]);
            p.qw = values[o + 3];
            p.qx = values[o + 4];
            p.qy = values[o + 5];
            p.qz = values[o + 6];
            p.scale = new UgpVector(values[o + 7], values[o + 8], values[o + 9]);
            p.magnitude = values[o + 10];
            return p;
        }

        public void SetParameters(int i, UgpParameters p)
        {
            int o = i * Stride;
            values[o] = p.mu.x;
            values[o + 1] = p.mu.y;
            values[o + 2] = p.mu.z;
            values[o + 3] = p.qw;
            values[o + 4] = p.qx;
            values[o + 5] = p.qy;
            values[o + 6] = p.qz;
            values[o + 7] = p.scale.x;
            values[o + 8] = p.scale.y;
            values[o + 9] = p.scale.z;
            values[o + 10] = p.magnitude;
        }

        public UgpVector Emission(int i)
        {
            return new UgpVector(values[i * Stride + 11], values[i * Stride + 12], values[i * Stride + 13]);
        }

        // After a step: scales and magnitudes are positive, rotations are normalised again
        public void Project(double minimumScale, double minimumMagnitude)
        {
            for (int i = 0; i < count; ++i)
            {
                int o = i * Stride;
                double norm = Math.Sqrt(values[o + 3] * values[o + 3] + values[o + 4] * values[o + 4] + values[o + 5] * values[o + 5] + values[o + 6] * values[o + 6]);
                if (norm > 0.0)
                {
                    for (int k = 3; k < 7; ++k)
                    {
                        values[o + k] /= norm;
                    }
                }
                for (int k = 7; k < 10; ++k)
                {
                    values[o + k] = Math.Max(values[o + k], minimumScale);
                }
                values[o + 10] = Math.Max(values[o + 10], minimumMagnitude);
                for (int k = 11; k < 14; ++k)
                {
                    values[o + k] = Math.Max(values[o + k], 0.0);
                }
            }
        }

        // The asset of the model (the kd-tree of the scene is built over it); the emission is the emission of the material
        public UgpAsset ToAsset()
        {
            UgpAsset asset = new UgpAsset();
            for (int i = 0; i < count; ++i)
            {
                asset.gaussians.Add(Parameters(i).ToGaussian());
                UgpClosure closure = new UgpClosure();
                closure.emissive = Emission(i);
                asset.materials.Add(new UgpMaterial(UgpSggx.Default(), closure));
            }
            return asset;
        }
    }

    public static class UgpTraversal
    {
        // The Gaussians that the ray meets, with the probability that each stops it. With saturate the ray ends where the summed probability reaches one (the
        // saturating distance t_sat of the paper): of the Gaussians of the leaf in which that happens all contribute, up to t_sat (the disambiguation of Section 5.2
        // with u = 1, which exhausts the contributing primitives instead of drawing one); without it every Gaussian is met whole (the relaxed C of Section 7.2).
        public static void Collect(UgpScene scene, UgpRay ray, bool saturate, List<UgpHit> hits)
        {
            hits.Clear();
            List<UgpHit> leaf = new List<UgpHit>();
            double cdf = 0.0;
            bool done = false;
            scene.IntersectAll(ray, delegate (int index, double t0, double t1, UgpGaussian p)
            {
                UgpHit hit = new UgpHit();
                hit.primitive = index;
                hit.t0 = t0;
                hit.t1 = t1;
                leaf.Add(hit);
                return true;
            }, delegate ()
            {
                if (leaf.Count == 0)
                {
                    return true;
                }
                double sum = 0.0;
                for (int i = 0; i < leaf.Count; ++i)
                {
                    UgpHit hit = leaf[i];
                    UgpRay segment = new UgpRay(ray.origin, ray.direction, hit.t0, hit.t1);
                    hit.probability = scene.asset.gaussians[hit.primitive].StopProbability(segment);
                    leaf[i] = hit;
                    sum += hit.probability;
                }
                if (!saturate || cdf + sum <= 1.0)
                {
                    hits.AddRange(leaf);
                    cdf += sum;
                }
                else
                {
                    // the depth at which the summed probability of the leaf reaches what is left
                    double target = 1.0 - cdf;
                    double low = double.PositiveInfinity, high = double.NegativeInfinity;
                    foreach (UgpHit hit in leaf)
                    {
                        low = Math.Min(low, hit.t0);
                        high = Math.Max(high, hit.t1);
                    }
                    for (int iteration = 0; iteration < 60; ++iteration)
                    {
                        double mid = 0.5 * (low + high);
                        double total = 0.0;
                        foreach (UgpHit hit in leaf)
                        {
                            if (mid > hit.t0)
                            {
                                total += scene.asset.gaussians[hit.primitive].StopProbability(new UgpRay(ray.origin, ray.direction, hit.t0, Math.Min(hit.t1, mid)));
                            }
                        }
                        if (total < target)
                        {
                            low = mid;
                        }
                        else
                        {
                            high = mid;
                        }
                    }
                    double saturating = 0.5 * (low + high);
                    foreach (UgpHit hit in leaf)
                    {
                        if (saturating > hit.t0)
                        {
                            UgpHit clipped = hit;
                            clipped.t1 = Math.Min(hit.t1, saturating);
                            clipped.probability = scene.asset.gaussians[hit.primitive].StopProbability(new UgpRay(ray.origin, ray.direction, clipped.t0, clipped.t1));
                            hits.Add(clipped);
                        }
                    }
                    done = true;
                }
                leaf.Clear();
                return !done;
            });
        }
    }
}
