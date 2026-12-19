// Unified Gaussian Primitives (Zhou, Wu, Yan, TOG 2026), Section 7.2 (transmittance optimisation) and Section 8 (radiance field reconstruction), written from the
// text of the paper (neither is in the release). The radiance field of Section 8 is the absorption and emission special case of the primitive:
//   L = sum_k I_k(t_k^-, min(t_k^+, t_sat)) L_e,k                                                                      (Equation 19)
// with the gradient of Equation 20. The loss is the combination of Equation 21, the Radiance Surface loss of Zhang et al. 2025 and the image losses (L1 and D-SSIM,
// lambda = 0.2), with the weight beta going from 0 to 1. The initialisation is the dense one of EDGS (Kotovenko et al. 2025): the pixels of the training views are
// matched to the views next to them and triangulated, and each match is a Gaussian. EDGS matches with RoMa, a network; here it is a patch search along the epipolar line.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace pbrt
{
    // UgpView Definition: a training view, the camera and the RGB image (rows from the top, three floats a pixel)
    public sealed class UgpView
    {
        public UgpCamera camera;
        public float[] image;
    }

    public static class UgpDataset
    {
        // A NeRF style dataset: transforms_<split>.json with camera_angle_x and frames of file_path and transform_matrix; the images are scaled down to maxWidth
        public static List<UgpView> LoadNerf(string directory, string split, int maxWidth, Allocator alloc)
        {
            string text = File.ReadAllText(Path.Combine(directory, "transforms_" + split + ".json"));
            JsonDocument document = JsonDocument.Parse(text);
            double fieldOfView = document.RootElement.GetProperty("camera_angle_x").GetDouble();
            List<UgpView> views = new List<UgpView>();
            foreach (JsonElement frame in document.RootElement.GetProperty("frames").EnumerateArray())
            {
                string name = frame.GetProperty("file_path").GetString();
                string path = Path.Combine(directory, name);
                if (!File.Exists(path))
                {
                    path = File.Exists(path + ".png") ? path + ".png" : path + ".exr";
                }
                ImageAndMetadata loaded = Image.Read(path, alloc);
                ImageChannelDesc channels = loaded.image.GetChannelDesc(new string[] { "R", "G", "B" });
                Image rgb = loaded.image.SelectChannels(channels, alloc);
                int width = rgb.Resolution().x, height = rgb.Resolution().y;
                int scale = Math.Max(1, (width + maxWidth - 1) / maxWidth);
                int outputWidth = width / scale, outputHeight = height / scale;
                float[] pixels = new float[outputWidth * outputHeight * 3];
                for (int y = 0; y < outputHeight; ++y)
                {
                    for (int x = 0; x < outputWidth; ++x)
                    {
                        for (int c = 0; c < 3; ++c)
                        {
                            double sum = 0.0;
                            for (int dy = 0; dy < scale; ++dy)
                            {
                                for (int dx = 0; dx < scale; ++dx)
                                {
                                    sum += rgb.GetChannel(new Point2i(x * scale + dx, y * scale + dy), c);
                                }
                            }
                            pixels[(y * outputWidth + x) * 3 + c] = (float)(sum / (scale * scale));
                        }
                    }
                }
                JsonElement matrix = frame.GetProperty("transform_matrix");
                double[,] m = new double[3, 4];
                for (int r = 0; r < 3; ++r)
                {
                    for (int c = 0; c < 4; ++c)
                    {
                        m[r, c] = matrix[r][c].GetDouble();
                    }
                }
                UgpMatrix rotation = UgpMatrix.FromRows(new UgpVector(m[0, 0], m[0, 1], m[0, 2]), new UgpVector(m[1, 0], m[1, 1], m[1, 2]), new UgpVector(m[2, 0], m[2, 1], m[2, 2]));
                UgpView view = new UgpView();
                view.camera = new UgpCamera(rotation, new UgpVector(m[0, 3], m[1, 3], m[2, 3]), outputWidth, outputHeight, fieldOfView);
                view.image = pixels;
                views.Add(view);
            }
            return views;
        }
    }

    // UgpSsim Definition: the structural similarity of 3DGS (a Gaussian window of 11 and sigma 1.5, zero padded) with its gradient with respect to the first image
    public static class UgpSsim
    {
        private const double C1 = 0.01 * 0.01, C2 = 0.03 * 0.03;
        private static readonly double[] window = MakeWindow();

        private static double[] MakeWindow()
        {
            double[] w = new double[11];
            double sum = 0.0;
            for (int i = 0; i < 11; ++i)
            {
                double d = i - 5;
                w[i] = Math.Exp(-d * d / (2.0 * 1.5 * 1.5));
                sum += w[i];
            }
            for (int i = 0; i < 11; ++i)
            {
                w[i] /= sum;
            }
            return w;
        }

        private static void Blur(double[] source, double[] destination, int width, int height)
        {
            double[] temporary = new double[source.Length];
            for (int y = 0; y < height; ++y)
            {
                for (int x = 0; x < width; ++x)
                {
                    double sum = 0.0;
                    for (int k = -5; k <= 5; ++k)
                    {
                        int xx = x + k;
                        if (xx >= 0 && xx < width)
                        {
                            sum += window[k + 5] * source[y * width + xx];
                        }
                    }
                    temporary[y * width + x] = sum;
                }
            }
            for (int y = 0; y < height; ++y)
            {
                for (int x = 0; x < width; ++x)
                {
                    double sum = 0.0;
                    for (int k = -5; k <= 5; ++k)
                    {
                        int yy = y + k;
                        if (yy >= 0 && yy < height)
                        {
                            sum += window[k + 5] * temporary[yy * width + x];
                        }
                    }
                    destination[y * width + x] = sum;
                }
            }
        }

        // The mean SSIM of x against y (RGB images); gradient receives weight times the derivative of the mean SSIM with respect to x (added)
        public static double Evaluate(float[] x, float[] y, int width, int height, double weight, float[] gradient)
        {
            int n = width * height;
            double total = 0.0;
            for (int channel = 0; channel < 3; ++channel)
            {
                double[] px = new double[n], py = new double[n], pxx = new double[n], pyy = new double[n], pxy = new double[n];
                for (int i = 0; i < n; ++i)
                {
                    double a = x[3 * i + channel], b = y[3 * i + channel];
                    px[i] = a;
                    py[i] = b;
                    pxx[i] = a * a;
                    pyy[i] = b * b;
                    pxy[i] = a * b;
                }
                double[] mu1 = new double[n], mu2 = new double[n], s11 = new double[n], s22 = new double[n], s12 = new double[n];
                Blur(px, mu1, width, height);
                Blur(py, mu2, width, height);
                Blur(pxx, s11, width, height);
                Blur(pyy, s22, width, height);
                Blur(pxy, s12, width, height);
                double[] dMu = new double[n], dS11 = new double[n], dS12 = new double[n];
                double perPixel = weight / (3.0 * n);
                for (int i = 0; i < n; ++i)
                {
                    double m1 = mu1[i], m2 = mu2[i];
                    double a = 2 * m1 * m2 + C1;
                    double b = 2 * (s12[i] - m1 * m2) + C2;
                    double c = m1 * m1 + m2 * m2 + C1;
                    double d = (s11[i] - m1 * m1) + (s22[i] - m2 * m2) + C2;
                    double ssim = a * b / (c * d);
                    total += ssim / (3.0 * n);
                    if (gradient != null)
                    {
                        dMu[i] = perPixel * ssim * (2 * m2 / a - 2 * m2 / b - 2 * m1 / c + 2 * m1 / d);
                        dS11[i] = perPixel * (-ssim / d);
                        dS12[i] = perPixel * ssim * 2.0 / b;
                    }
                }
                if (gradient != null)
                {
                    double[] fMu = new double[n], fS11 = new double[n], fS12 = new double[n];
                    Blur(dMu, fMu, width, height);
                    Blur(dS11, fS11, width, height);
                    Blur(dS12, fS12, width, height);
                    for (int i = 0; i < n; ++i)
                    {
                        gradient[3 * i + channel] += (float)(fMu[i] + 2.0 * px[i] * fS11[i] + py[i] * fS12[i]);
                    }
                }
            }
            return total;
        }
    }

    // UgpTransmittanceView Definition: a camera and the transmittance of the source asset along its rays (the C of Equation 18: 1 where the source stops the ray)
    public sealed class UgpTransmittanceView
    {
        public UgpCamera camera;
        public float[] target;

        // The target of a mesh: the ray is stopped (1) where it meets the mesh
        public static UgpTransmittanceView FromMesh(UgpMesh mesh, UgpCamera camera)
        {
            UgpTransmittanceView view = new UgpTransmittanceView();
            view.camera = camera;
            view.target = new float[camera.width * camera.height];
            Parallel.For(0, camera.height, y =>
            {
                for (int x = 0; x < camera.width; ++x)
                {
                    UgpRay ray = camera.Ray(x + 0.5, y + 0.5);
                    double distance;
                    view.target[y * camera.width + x] = mesh.Intersect(ray.origin, ray.direction, out distance) ? 1.0f : 0.0f;
                }
            });
            return view;
        }
    }

    public sealed class UgpOptimizerSettings
    {
        public int iterations = 50;
        // Section 7.2: 2e-5 for the rotation and 1e-4 for everything else
        public double rotationRate = 2e-5, otherRate = 1e-4;
        public ulong seed = 1;
    }

    // UgpTransmittanceOptimizer Definition: Section 7.2. The transmittance images of the model are made to match those of the source with the L2 loss over several
    // views, one ray for each pixel with a jittered position. C of Equation 18 is relaxed: it is the sum over all the Gaussians the ray meets (it can be above one).
    public static class UgpTransmittanceOptimizer
    {
        public static UgpAsset Optimize(UgpAsset asset, IList<UgpTransmittanceView> views, UgpOptimizerSettings settings, Action<int, double> log)
        {
            UgpModel model = new UgpModel(asset);
            int stride = UgpModel.Stride;
            double[] gradient = new double[model.values.Length];
            double[] rates = new double[model.values.Length];
            for (int i = 0; i < model.count; ++i)
            {
                for (int k = 0; k < stride; ++k)
                {
                    rates[i * stride + k] = (k >= 3 && k < 7) ? settings.rotationRate : settings.otherRate;
                }
            }
            UgpAdam adam = new UgpAdam(model.values.Length);
            UgpRandom random = new UgpRandom(settings.seed, 7);
            for (int iteration = 0; iteration < settings.iterations; ++iteration)
            {
                UgpScene scene = new UgpScene(model.ToAsset());
                Array.Clear(gradient, 0, gradient.Length);
                double loss = 0.0;
                object gate = new object();
                ulong iterationSeed = (ulong)(random.NextUInt()) | ((ulong)random.NextUInt() << 32);
                double pixels = 0.0;
                foreach (UgpTransmittanceView view in views)
                {
                    pixels += view.camera.width * view.camera.height;
                }
                foreach (UgpTransmittanceView view in views)
                {
                    UgpCamera camera = view.camera;
                    Parallel.For(0, camera.height, () => new double[model.values.Length], (y, state, local) =>
                    {
                        UgpRandom rng = new UgpRandom(iterationSeed, (ulong)(y * 2 + 1));
                        List<UgpHit> hits = new List<UgpHit>();
                        double rowLoss = 0.0;
                        double[] g = new double[UgpParameters.Count];
                        for (int x = 0; x < camera.width; ++x)
                        {
                            UgpRay ray = camera.Ray(x + rng.Next(), y + rng.Next());
                            UgpTraversal.Collect(scene, ray, true, hits);
                            double c = 0.0;
                            foreach (UgpHit hit in hits)
                            {
                                c += hit.probability;
                            }
                            double difference = c - view.target[y * camera.width + x];
                            rowLoss += difference * difference;
                            double upstream = 2.0 * difference / pixels;
                            foreach (UgpHit hit in hits)
                            {
                                model.Parameters(hit.primitive).StopProbability(ray.origin, ray.direction, hit.t0, hit.t1, g);
                                int o = hit.primitive * stride;
                                for (int k = 0; k < UgpParameters.Count; ++k)
                                {
                                    local[o + k] += upstream * g[k];
                                }
                            }
                        }
                        lock (gate)
                        {
                            loss += rowLoss / pixels;
                        }
                        return local;
                    }, local =>
                    {
                        lock (gate)
                        {
                            for (int i = 0; i < gradient.Length; ++i)
                            {
                                gradient[i] += local[i];
                            }
                        }
                    });
                }
                if (log != null)
                {
                    log(iteration, loss);
                }
                adam.Step(model.values, gradient, rates);
                model.Project(1e-7, 1e-7);
            }
            // the optimisation moves the Gaussians only: the materials (the closures and the normal distributions) are those of the asset
            UgpAsset optimised = model.ToAsset();
            for (int i = 0; i < optimised.Count; ++i)
            {
                optimised.materials[i] = asset.materials[i];
            }
            return optimised;
        }

        // The views of a mesh from a ring of cameras on a sphere around its box (a Fibonacci spiral of directions), and the optimisation against them
        public static UgpAsset OptimizeAgainstMesh(UgpAsset asset, UgpMesh mesh, int viewCount, int resolution, UgpOptimizerSettings settings, Action<int, double> log)
        {
            UgpVector min = new UgpVector(double.MaxValue, double.MaxValue, double.MaxValue), max = new UgpVector(-double.MaxValue, -double.MaxValue, -double.MaxValue);
            foreach (UgpVector p in mesh.positions)
            {
                min = new UgpVector(Math.Min(min.x, p.x), Math.Min(min.y, p.y), Math.Min(min.z, p.z));
                max = new UgpVector(Math.Max(max.x, p.x), Math.Max(max.y, p.y), Math.Max(max.z, p.z));
            }
            UgpVector centre = (min + max) * 0.5;
            double radius = 0.5 * (max - min).Norm();
            double fieldOfView = 0.6;
            double distance = radius / Math.Sin(0.5 * fieldOfView * 0.9);
            List<UgpTransmittanceView> views = new List<UgpTransmittanceView>();
            for (int i = 0; i < viewCount; ++i)
            {
                double z = 1.0 - 2.0 * (i + 0.5) / viewCount;
                double ring = Math.Sqrt(Math.Max(0.0, 1.0 - z * z)), angle = i * 2.399963229728653;
                UgpVector direction = new UgpVector(ring * Math.Cos(angle), ring * Math.Sin(angle), z);
                UgpVector up = Math.Abs(z) > 0.95 ? new UgpVector(0, 1, 0) : new UgpVector(0, 0, 1);
                views.Add(UgpTransmittanceView.FromMesh(mesh, UgpCamera.LookAt(centre + direction * distance, centre, up, resolution, resolution, fieldOfView)));
            }
            return Optimize(asset, views, settings, log);
        }

        // (C is the sum of the stop probabilities up to the saturating distance, as the rays of the renderer have it: a ray that the Gaussians stop with certainty has C = 1)
        // The loss of the model against the views (the mean square error of C over the pixel centres)
        public static double Loss(UgpAsset asset, IList<UgpTransmittanceView> views)
        {
            UgpScene scene = new UgpScene(asset);
            double total = 0.0, pixels = 0.0;
            object gate = new object();
            foreach (UgpTransmittanceView view in views)
            {
                UgpCamera camera = view.camera;
                Parallel.For(0, camera.height, y =>
                {
                    List<UgpHit> hits = new List<UgpHit>();
                    double row = 0.0;
                    for (int x = 0; x < camera.width; ++x)
                    {
                        UgpTraversal.Collect(scene, camera.Ray(x + 0.5, y + 0.5), true, hits);
                        double c = 0.0;
                        foreach (UgpHit hit in hits)
                        {
                            c += hit.probability;
                        }
                        double difference = c - view.target[y * camera.width + x];
                        row += difference * difference;
                    }
                    lock (gate)
                    {
                        total += row;
                    }
                });
                pixels += camera.width * camera.height;
            }
            return total / pixels;
        }
    }

    public sealed class UgpReconstructionSettings
    {
        public int iterations = 1000;
        // lambda of Equation 21
        public double ssimWeight = 0.2;
        // beta goes from 0 to 1 linearly over this fraction of the iterations ("gradually transition"; the fraction is a choice)
        public double betaFraction = 0.5;
        // the value that beta starts at (the paper only says that the loss gradually transitions)
        public double betaStart = 0.0;
        // the learning rates of 3DGS: the position (times the extent of the scene, decaying to a hundredth), the rotation, the log scale and the log magnitude
        public double positionRate = 1.6e-4, rotationRate = 1e-3, scaleRate = 5e-3, magnitudeRate = 5e-2, emissionRate = 5e-3;
        public double sceneExtent = 1.0;
        // a Gaussian whose opacity along its shortest axis is below this is pruned (EDGS: densification off, pruning on)
        public int pruneInterval = 100;
        public double pruneOpacity = 1.0 / 255.0;
        public ulong seed = 1;
    }

    // UgpRadianceField Definition: Section 8
    public static class UgpRadianceField
    {
        // The radiance of the pixel centres (or the jittered positions when rng is given) of the model, Equation 19 with the saturating distance
        public static float[] Render(UgpScene scene, UgpCamera camera, UgpRandom jitterSource)
        {
            float[] image = new float[camera.width * camera.height * 3];
            ulong seed = jitterSource != null ? (ulong)jitterSource.NextUInt() : 0;
            Parallel.For(0, camera.height, y =>
            {
                List<UgpHit> hits = new List<UgpHit>();
                UgpRandom rng = new UgpRandom(seed, (ulong)(y * 2 + 1));
                for (int x = 0; x < camera.width; ++x)
                {
                    UgpRay ray = jitterSource != null ? camera.Ray(x + rng.Next(), y + rng.Next()) : camera.Ray(x + 0.5, y + 0.5);
                    UgpTraversal.Collect(scene, ray, true, hits);
                    double r = 0, g = 0, b = 0;
                    foreach (UgpHit hit in hits)
                    {
                        UgpVector emission = scene.asset.materials[hit.primitive].closure.emissive;
                        r += hit.probability * emission.x;
                        g += hit.probability * emission.y;
                        b += hit.probability * emission.z;
                    }
                    int o = (y * camera.width + x) * 3;
                    image[o] = (float)r;
                    image[o + 1] = (float)g;
                    image[o + 2] = (float)b;
                }
            });
            return image;
        }

        public static double Psnr(float[] a, float[] b)
        {
            double sum = 0.0;
            for (int i = 0; i < a.Length; ++i)
            {
                double d = Math.Min(Math.Max(a[i], 0.0), 1.0) - Math.Min(Math.Max(b[i], 0.0), 1.0);
                sum += d * d;
            }
            double mse = sum / a.Length;
            return mse <= 0.0 ? 100.0 : -10.0 * Math.Log10(mse);
        }

        // The estimated opacity of a Gaussian along its shortest axis (the stop probability of a ray through the centre)
        public static double Opacity(UgpGaussian gaussian)
        {
            return 0.5 * gaussian.intensityScale / gaussian.ViewScaleFactor(gaussian.normal);
        }

        // Trains the model. The Gaussians are asset.gaussians with the radiance as the emission of their materials.
        public static UgpAsset Train(UgpAsset initial, IList<UgpView> views, UgpReconstructionSettings settings, Action<int, double, double> log)
        {
            UgpModel model = new UgpModel(initial);
            int stride = UgpModel.Stride;
            double[] theta = ToTheta(model);
            double[] gradient = new double[theta.Length];
            double[] rates = new double[theta.Length];
            UgpAdam adam = new UgpAdam(theta.Length);
            UgpRandom random = new UgpRandom(settings.seed, 11);
            int[] order = new int[views.Count];
            int cursor = views.Count;
            for (int iteration = 0; iteration < settings.iterations; ++iteration)
            {
                if (cursor >= order.Length)
                {
                    for (int i = 0; i < order.Length; ++i)
                    {
                        order[i] = i;
                    }
                    for (int i = order.Length - 1; i > 0; --i)
                    {
                        int j = (int)(random.Next() * (i + 1));
                        int swap = order[i];
                        order[i] = order[j];
                        order[j] = swap;
                    }
                    cursor = 0;
                }
                UgpView view = views[order[cursor++]];
                double beta = Math.Min(1.0, settings.betaStart + (1.0 - settings.betaStart) * iteration / Math.Max(1.0, settings.betaFraction * settings.iterations));
                double decay = Math.Pow(0.01, (double)iteration / Math.Max(1, settings.iterations));
                for (int i = 0; i < model.count; ++i)
                {
                    for (int k = 0; k < stride; ++k)
                    {
                        double rate;
                        if (k < 3)
                        {
                            rate = settings.positionRate * settings.sceneExtent * decay;
                        }
                        else if (k < 7)
                        {
                            rate = settings.rotationRate;
                        }
                        else if (k < 10)
                        {
                            rate = settings.scaleRate;
                        }
                        else if (k == 10)
                        {
                            rate = settings.magnitudeRate;
                        }
                        else
                        {
                            rate = settings.emissionRate;
                        }
                        rates[i * stride + k] = rate;
                    }
                }
                Apply(theta, model);
                UgpScene scene = new UgpScene(model.ToAsset());
                double loss = Step(scene, model, view, beta, settings, random, gradient);
                // the gradients with respect to the logarithms of the scale and of the magnitude
                for (int i = 0; i < model.count; ++i)
                {
                    int o = i * stride;
                    for (int k = 7; k < 11; ++k)
                    {
                        gradient[o + k] *= model.values[o + k];
                    }
                }
                adam.Step(theta, gradient, rates);
                for (int i = 0; i < model.count; ++i)
                {
                    int o = i * stride;
                    double norm = Math.Sqrt(theta[o + 3] * theta[o + 3] + theta[o + 4] * theta[o + 4] + theta[o + 5] * theta[o + 5] + theta[o + 6] * theta[o + 6]);
                    for (int k = 3; k < 7; ++k)
                    {
                        theta[o + k] /= norm;
                    }
                    for (int k = 11; k < 14; ++k)
                    {
                        theta[o + k] = Math.Max(theta[o + k], 0.0);
                    }
                }
                if (log != null)
                {
                    log(iteration, loss, beta);
                }
                if (settings.pruneInterval > 0 && (iteration + 1) % settings.pruneInterval == 0 && iteration + 1 < settings.iterations)
                {
                    Apply(theta, model);
                    UgpAsset current = model.ToAsset();
                    UgpAsset kept = new UgpAsset();
                    for (int i = 0; i < current.Count; ++i)
                    {
                        if (Opacity(current.gaussians[i]) >= settings.pruneOpacity)
                        {
                            kept.gaussians.Add(current.gaussians[i]);
                            kept.materials.Add(current.materials[i]);
                        }
                    }
                    if (log != null)
                    {
                        double meanScale = 0.0, meanMagnitude = 0.0;
                        for (int i = 0; i < current.Count; ++i)
                        {
                            meanScale += (current.gaussians[i].scale.x + current.gaussians[i].scale.y + current.gaussians[i].scale.z) / 3.0;
                            meanMagnitude += current.gaussians[i].intensityScale;
                        }
                        Console.Error.WriteLine("prune: " + current.Count + " -> " + kept.Count + ", mean scale " + meanScale / current.Count + ", mean magnitude " + meanMagnitude / current.Count);
                    }
                    if (kept.Count < current.Count && kept.Count > 0)
                    {
                        model = new UgpModel(kept);
                        theta = ToTheta(model);
                        gradient = new double[theta.Length];
                        rates = new double[theta.Length];
                        adam = new UgpAdam(theta.Length);
                    }
                }
            }
            Apply(theta, model);
            return model.ToAsset();
        }

        private static double[] ToTheta(UgpModel model)
        {
            double[] theta = (double[])model.values.Clone();
            for (int i = 0; i < model.count; ++i)
            {
                int o = i * UgpModel.Stride;
                for (int k = 7; k < 11; ++k)
                {
                    theta[o + k] = Math.Log(Math.Max(theta[o + k], 1e-12));
                }
            }
            return theta;
        }

        private static void Apply(double[] theta, UgpModel model)
        {
            for (int i = 0; i < model.count; ++i)
            {
                int o = i * UgpModel.Stride;
                for (int k = 0; k < UgpModel.Stride; ++k)
                {
                    model.values[o + k] = (k >= 7 && k < 11) ? Math.Exp(theta[o + k]) : theta[o + k];
                }
            }
        }

        // The forward and backward pass of one view: the gradient of the loss with respect to the model values (positions, quaternions, scales, magnitudes, emissions)
        private static double Step(UgpScene scene, UgpModel model, UgpView view, double beta, UgpReconstructionSettings settings, UgpRandom random, double[] gradient)
        {
            UgpCamera camera = view.camera;
            int width = camera.width, height = camera.height, pixels = width * height;
            int stride = UgpModel.Stride;
            Array.Clear(gradient, 0, gradient.Length);
            UgpHit[][] pixelHits = new UgpHit[pixels][];
            UgpRay[] rays = new UgpRay[pixels];
            float[] rendered = new float[pixels * 3];
            ulong seed = (ulong)random.NextUInt();
            Parallel.For(0, height, y =>
            {
                List<UgpHit> hits = new List<UgpHit>();
                UgpRandom rng = new UgpRandom(seed, (ulong)(y * 2 + 1));
                for (int x = 0; x < width; ++x)
                {
                    UgpRay ray = camera.Ray(x + rng.Next(), y + rng.Next());
                    UgpTraversal.Collect(scene, ray, true, hits);
                    int index = y * width + x;
                    pixelHits[index] = hits.ToArray();
                    rays[index] = ray;
                    double r = 0, g = 0, b = 0;
                    foreach (UgpHit hit in hits)
                    {
                        UgpVector emission = model.Emission(hit.primitive);
                        r += hit.probability * emission.x;
                        g += hit.probability * emission.y;
                        b += hit.probability * emission.z;
                    }
                    rendered[3 * index] = (float)r;
                    rendered[3 * index + 1] = (float)g;
                    rendered[3 * index + 2] = (float)b;
                }
            });
            // the image losses: L1 and D-SSIM, and the derivative of beta ((1 - lambda) L1 + lambda D-SSIM) with respect to the pixels
            float[] imageGradient = new float[pixels * 3];
            double l1 = 0.0;
            double lambda = settings.ssimWeight;
            for (int i = 0; i < rendered.Length; ++i)
            {
                double d = rendered[i] - view.image[i];
                l1 += Math.Abs(d);
                imageGradient[i] = (float)(beta * (1.0 - lambda) * Math.Sign(d) / rendered.Length);
            }
            l1 /= rendered.Length;
            double ssim = 0.0;
            if (beta > 0.0 && lambda > 0.0)
            {
                // D-SSIM = (1 - SSIM) / 2
                ssim = UgpSsim.Evaluate(rendered, view.image, width, height, -0.5 * beta * lambda, imageGradient);
            }
            double dssim = 0.5 * (1.0 - ssim);
            // the Radiance Surface loss of every ray, and the gradients through the sums of Equations 19 and 20
            double radianceSurface = 0.0;
            object gate = new object();
            Parallel.For(0, height, () => new double[gradient.Length], (y, state, local) =>
            {
                double[] g = new double[UgpParameters.Count];
                double rowLoss = 0.0;
                for (int x = 0; x < width; ++x)
                {
                    int index = y * width + x;
                    // the gradients use the rays and the hits that rendered the image
                    UgpHit[] hits = pixelHits[index];
                    UgpVector target = new UgpVector(view.image[3 * index], view.image[3 * index + 1], view.image[3 * index + 2]);
                    UgpVector upstream = new UgpVector(imageGradient[3 * index], imageGradient[3 * index + 1], imageGradient[3 * index + 2]);
                    foreach (UgpHit hit in hits)
                    {
                        UgpVector emission = model.Emission(hit.primitive);
                        UgpVector difference = emission - target;
                        double surfaceLoss = (Math.Abs(difference.x) + Math.Abs(difference.y) + Math.Abs(difference.z)) / 3.0;
                        rowLoss += hit.probability * surfaceLoss;
                        // dLoss / d probability: the radiance surface term and the image term
                        double dProbability = (1.0 - beta) * surfaceLoss / pixels + emission.Dot(upstream);
                        UgpVector dEmission = new UgpVector(
                            (1.0 - beta) * hit.probability * Math.Sign(difference.x) / (3.0 * pixels) + hit.probability * upstream.x,
                            (1.0 - beta) * hit.probability * Math.Sign(difference.y) / (3.0 * pixels) + hit.probability * upstream.y,
                            (1.0 - beta) * hit.probability * Math.Sign(difference.z) / (3.0 * pixels) + hit.probability * upstream.z);
                        UgpRay segmentRay = rays[index];
                        int o = hit.primitive * stride;
                        model.Parameters(hit.primitive).StopProbability(segmentRay.origin, segmentRay.direction, hit.t0, hit.t1, g);
                        for (int k = 0; k < UgpParameters.Count; ++k)
                        {
                            local[o + k] += dProbability * g[k];
                        }
                        local[o + 11] += dEmission.x;
                        local[o + 12] += dEmission.y;
                        local[o + 13] += dEmission.z;
                    }
                }
                lock (gate)
                {
                    radianceSurface += rowLoss;
                }
                return local;
            }, local =>
            {
                lock (gate)
                {
                    for (int i = 0; i < gradient.Length; ++i)
                    {
                        gradient[i] += local[i];
                    }
                }
            });
            radianceSurface /= pixels;
            return (1.0 - beta) * radianceSurface + beta * ((1.0 - lambda) * l1 + lambda * dssim);
        }
    }
}
