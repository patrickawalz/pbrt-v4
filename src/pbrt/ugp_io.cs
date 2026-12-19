// (not in pbrt-v4) ugp_io.cs
//
// Unified Gaussian Primitives: the scene files of the released renderer. The PLY of the original 3DGS and the PLY of the unified format (the comment
// gsr_scene, 29 floats a Gaussian), the writer of the latter, the compressed .gsrc, the similarity transform that places a model, the built in
// scenes (random, ellipsoid and cylinder), and the merge of several models into one asset.

using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace pbrt
{
    // UgpQuaternion Definition: a rotation in the order of the released code (w, x, y, z)
    public struct UgpQuaternion
    {
        public double w, x, y, z;

        public UgpQuaternion(double w, double x, double y, double z)
        {
            this.w = w;
            this.x = x;
            this.y = y;
            this.z = z;
        }

        public static UgpQuaternion Identity
        {
            get { return new UgpQuaternion(1, 0, 0, 0); }
        }

        public UgpQuaternion Normalized()
        {
            double norm = Math.Sqrt(w * w + x * x + y * y + z * z);
            return new UgpQuaternion(w / norm, x / norm, y / norm, z / norm);
        }

        public static UgpQuaternion operator *(UgpQuaternion a, UgpQuaternion b)
        {
            return new UgpQuaternion(a.w * b.w - a.x * b.x - a.y * b.y - a.z * b.z,
                                     a.w * b.x + a.x * b.w + a.y * b.z - a.z * b.y,
                                     a.w * b.y + a.y * b.w + a.z * b.x - a.x * b.z,
                                     a.w * b.z + a.z * b.w + a.x * b.y - a.y * b.x);
        }

        public UgpMatrix ToMatrix()
        {
            double tx = 2.0 * x, ty = 2.0 * y, tz = 2.0 * z;
            double twx = tx * w, twy = ty * w, twz = tz * w;
            double txx = tx * x, txy = ty * x, txz = tz * x;
            double tyy = ty * y, tyz = tz * y, tzz = tz * z;
            return UgpMatrix.FromRows(new UgpVector(1.0 - (tyy + tzz), txy - twz, txz + twy),
                                      new UgpVector(txy + twz, 1.0 - (txx + tzz), tyz - twx),
                                      new UgpVector(txz - twy, tyz + twx, 1.0 - (txx + tyy)));
        }

        public static UgpQuaternion FromMatrix(UgpMatrix m)
        {
            double[] q = new double[4];
            double w;
            double trace = m[0, 0] + m[1, 1] + m[2, 2];
            if (trace > 0.0)
            {
                double t = Math.Sqrt(trace + 1.0);
                w = 0.5 * t;
                t = 0.5 / t;
                q[0] = (m[2, 1] - m[1, 2]) * t;
                q[1] = (m[0, 2] - m[2, 0]) * t;
                q[2] = (m[1, 0] - m[0, 1]) * t;
            }
            else
            {
                int i = 0;
                if (m[1, 1] > m[0, 0])
                {
                    i = 1;
                }
                if (m[2, 2] > m[i, i])
                {
                    i = 2;
                }
                int j = (i + 1) % 3;
                int k = (j + 1) % 3;
                double t = Math.Sqrt(m[i, i] - m[j, j] - m[k, k] + 1.0);
                q[i] = 0.5 * t;
                t = 0.5 / t;
                w = (m[k, j] - m[j, k]) * t;
                q[j] = (m[j, i] + m[i, j]) * t;
                q[k] = (m[k, i] + m[i, k]) * t;
            }
            return new UgpQuaternion(w, q[0], q[1], q[2]);
        }
    }

    // UgpSimilarity Definition: a rotation, a uniform positive scale and a translation (the transform of a model, decompose_similarity)
    public sealed class UgpSimilarity
    {
        public UgpSimilarity(UgpMatrix linear, UgpVector translation)
        {
            this.linear = linear;
            this.translation = translation;
            scale = Math.Cbrt(linear.Determinant());
            if (!(scale > 0.0))
            {
                throw new ArgumentException("A similarity transform must have a positive uniform scale (no mirroring).");
            }
            UgpMatrix unscaled = UgpMatrix.FromRows(linear.Row(0) / scale, linear.Row(1) / scale, linear.Row(2) / scale);
            rotation = UgpQuaternion.FromMatrix(unscaled).Normalized();
        }

        public UgpMatrix linear;
        public UgpVector translation;
        public double scale;
        public UgpQuaternion rotation;

        public UgpVector Point(UgpVector p)
        {
            return linear * p + translation;
        }

        // The transform of a normal: the inverse transpose of the linear part, which is the linear part over the square of the scale
        public UgpVector Normal(UgpVector n)
        {
            return (linear * n / (scale * scale)).Normalized();
        }

        public void ApplyToParameters(ref UgpVector mu, ref UgpQuaternion q, ref UgpVector gaussianScale)
        {
            mu = Point(mu);
            q = (rotation * q).Normalized();
            gaussianScale = gaussianScale * scale;
        }

        public UgpSggx ApplyToSggx(UgpSggx sggx)
        {
            if (sggx.IsDelta())
            {
                return UgpSggx.FromDeltaNormal(Normal(sggx.DeltaNormal()));
            }
            UgpMatrix r = rotation.ToMatrix();
            return UgpSggx.FromMatrix(r * sggx.ToMatrix() * r.Transposed());
        }
    }

    // UgpSphereMapping Definition: the area preserving map of the unit square to the sphere of Clarberg (ks/sphere_mapping.h), with the polynomial
    // approximations of the trigonometric functions of the released code, so that the delta normals of a .gsrc decode as they were encoded
    public static class UgpSphereMapping
    {
        private const double S1 = 0.7853975892066955566406250000000000, S2 = -0.0807407423853874206542968750000000;
        private const double S3 = 0.0024843954015523195266723632812500, S4 = -0.0000341485538228880614042282104492;
        private const double C1 = 0.9999932952821962577665326692990000, C2 = -0.3083711259464511647371969120320000;
        private const double C3 = 0.0157862649459062213825197189573000, C4 = -0.0002983708648233575495551227373110;
        private const double T1 = 0.406758566246788489601959989e-5, T2 = 0.636226545274016134946890922156;
        private const double T3 = 0.61572017898280213493197203466e-2, T4 = -0.247333733281268944196501420480;
        private const double T5 = 0.881770664775316294736387951347e-1, T6 = 0.419038818029165735901852432784e-1;
        private const double T7 = -0.251390972343483509333252996350e-1;

        public static UgpVector SquareToSphere(double pu, double pv)
        {
            double u = 2.0 * pu - 1.0;
            double v = 2.0 * pv - 1.0;
            bool negativeU = double.IsNegative(u);
            bool negativeV = double.IsNegative(v);
            u = Math.Abs(u);
            v = Math.Abs(v);
            double signedDistance = 1.0 - (u + v);
            double r = 1.0 - Math.Abs(signedDistance);
            double phi = r == 0.0 ? 1.0 : (v - u) / r + 1.0;
            double r2 = r * r;
            double z = 1.0 - r2;
            if (double.IsNegative(signedDistance))
            {
                z = -z;
            }
            double sinTheta = r * Math.Sqrt(2.0 - r2);
            double phi2 = phi * phi;
            double sp = S3 + S4 * phi2;
            sp = S2 + sp * phi2;
            sp = S1 + sp * phi2;
            double sinPhi = sp * phi;
            double cp = C3 + C4 * phi2;
            cp = C2 + cp * phi2;
            cp = C1 + cp * phi2;
            double cosPhi = cp;
            if (negativeU)
            {
                cosPhi = -cosPhi;
            }
            if (negativeV)
            {
                sinPhi = -sinPhi;
            }
            return new UgpVector(sinTheta * cosPhi, sinTheta * sinPhi, z);
        }

        public static void SphereToSquare(UgpVector d, out double u, out double v)
        {
            double x = Math.Abs(d.x), y = Math.Abs(d.y), z = Math.Abs(d.z);
            double r = Math.Sqrt(Math.Max(1.0 - z, 0.0));
            double a = Math.Max(x, y);
            double b = Math.Min(x, y);
            b = a == 0.0 ? 0.0 : b / a;
            double phi = T6 + T7 * b;
            phi = T5 + phi * b;
            phi = T4 + phi * b;
            phi = T3 + phi * b;
            phi = T2 + phi * b;
            phi = T1 + phi * b;
            if (x < y)
            {
                phi = 1.0 - phi;
            }
            v = phi * r;
            u = r - v;
            if (d.z < 0.0)
            {
                double swap = u;
                u = 1.0 - v;
                v = 1.0 - swap;
            }
            if (double.IsNegative(d.x))
            {
                u = -u;
            }
            if (double.IsNegative(d.y))
            {
                v = -v;
            }
            u = 0.5 * (u + 1.0);
            v = 0.5 * (v + 1.0);
        }
    }

    // UgpPlyFile Definition: the vertex element of a PLY file, the properties that were asked for as columns
    public sealed class UgpPlyFile
    {
        public List<string> comments = new List<string>();
        public int count;
        public Dictionary<string, float[]> columns = new Dictionary<string, float[]>();

        private sealed class PlyProperty
        {
            public string name, type, countType;
            public bool isList;
        }

        private static int SizeOf(string type)
        {
            switch (type)
            {
                case "char": case "int8": case "uchar": case "uint8": return 1;
                case "short": case "int16": case "ushort": case "uint16": return 2;
                case "int": case "int32": case "uint": case "uint32": case "float": case "float32": return 4;
                case "double": case "float64": return 8;
                default: throw new InvalidDataException("Unknown PLY property type " + type);
            }
        }

        private static double ReadBinary(byte[] data, ref int position, string type, bool littleEndian)
        {
            ReadOnlySpan<byte> span = new ReadOnlySpan<byte>(data, position, SizeOf(type));
            position += span.Length;
            switch (type)
            {
                case "char": case "int8": return (sbyte)span[0];
                case "uchar": case "uint8": return span[0];
                case "short": case "int16": return littleEndian ? BinaryPrimitives.ReadInt16LittleEndian(span) : BinaryPrimitives.ReadInt16BigEndian(span);
                case "ushort": case "uint16": return littleEndian ? BinaryPrimitives.ReadUInt16LittleEndian(span) : BinaryPrimitives.ReadUInt16BigEndian(span);
                case "int": case "int32": return littleEndian ? BinaryPrimitives.ReadInt32LittleEndian(span) : BinaryPrimitives.ReadInt32BigEndian(span);
                case "uint": case "uint32": return littleEndian ? BinaryPrimitives.ReadUInt32LittleEndian(span) : BinaryPrimitives.ReadUInt32BigEndian(span);
                case "float": case "float32": return littleEndian ? BinaryPrimitives.ReadSingleLittleEndian(span) : BinaryPrimitives.ReadSingleBigEndian(span);
                default: return littleEndian ? BinaryPrimitives.ReadDoubleLittleEndian(span) : BinaryPrimitives.ReadDoubleBigEndian(span);
            }
        }

        // Reads the header, and the vertex element's properties named in `wanted`, as tinyply's request_properties_from_element does
        public static UgpPlyFile Read(string path, ICollection<string> wanted)
        {
            byte[] data = File.ReadAllBytes(path);
            UgpPlyFile file = new UgpPlyFile();
            int position = 0;
            Func<string> readLine = delegate ()
            {
                int start = position;
                while (position < data.Length && data[position] != (byte)'\n')
                {
                    ++position;
                }
                string line = Encoding.ASCII.GetString(data, start, position - start).TrimEnd('\r');
                ++position;
                return line;
            };
            if (readLine().Trim() != "ply")
            {
                throw new InvalidDataException("Not a PLY file: " + path);
            }
            string format = "";
            List<KeyValuePair<string, int>> elements = new List<KeyValuePair<string, int>>();
            Dictionary<string, List<PlyProperty>> properties = new Dictionary<string, List<PlyProperty>>();
            string currentElement = null;
            while (true)
            {
                string line = readLine();
                string[] tokens = line.Split(new char[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                if (tokens.Length == 0)
                {
                    continue;
                }
                if (tokens[0] == "end_header")
                {
                    break;
                }
                if (tokens[0] == "format")
                {
                    format = tokens[1];
                }
                else if (tokens[0] == "comment")
                {
                    file.comments.Add(line.Length > 8 ? line.Substring(8) : "");
                }
                else if (tokens[0] == "element")
                {
                    currentElement = tokens[1];
                    elements.Add(new KeyValuePair<string, int>(tokens[1], int.Parse(tokens[2], CultureInfo.InvariantCulture)));
                    properties[currentElement] = new List<PlyProperty>();
                }
                else if (tokens[0] == "property")
                {
                    PlyProperty property = new PlyProperty();
                    if (tokens[1] == "list")
                    {
                        property.isList = true;
                        property.countType = tokens[2];
                        property.type = tokens[3];
                        property.name = tokens[4];
                    }
                    else
                    {
                        property.type = tokens[1];
                        property.name = tokens[2];
                    }
                    properties[currentElement].Add(property);
                }
            }
            bool ascii = format == "ascii";
            bool littleEndian = format != "binary_big_endian";
            string[] asciiTokens = null;
            int asciiPosition = 0;
            if (ascii)
            {
                asciiTokens = Encoding.ASCII.GetString(data, position, data.Length - position).Split(new char[] { ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            }
            foreach (KeyValuePair<string, int> element in elements)
            {
                List<PlyProperty> elementProperties = properties[element.Key];
                bool isVertex = element.Key == "vertex";
                float[][] targets = new float[elementProperties.Count][];
                if (isVertex)
                {
                    file.count = element.Value;
                    for (int p = 0; p < elementProperties.Count; ++p)
                    {
                        if (wanted.Contains(elementProperties[p].name))
                        {
                            targets[p] = new float[element.Value];
                            file.columns[elementProperties[p].name] = targets[p];
                        }
                    }
                }
                for (int i = 0; i < element.Value; ++i)
                {
                    for (int p = 0; p < elementProperties.Count; ++p)
                    {
                        PlyProperty property = elementProperties[p];
                        if (property.isList)
                        {
                            double listCount = ascii ? double.Parse(asciiTokens[asciiPosition++], CultureInfo.InvariantCulture) : ReadBinary(data, ref position, property.countType, littleEndian);
                            for (int k = 0; k < (int)listCount; ++k)
                            {
                                if (ascii)
                                {
                                    ++asciiPosition;
                                }
                                else
                                {
                                    position += SizeOf(property.type);
                                }
                            }
                            continue;
                        }
                        double value = ascii ? double.Parse(asciiTokens[asciiPosition++], CultureInfo.InvariantCulture) : ReadBinary(data, ref position, property.type, littleEndian);
                        if (targets[p] != null)
                        {
                            targets[p][i] = (float)value;
                        }
                    }
                }
            }
            return file;
        }

        public float[] Column(string name)
        {
            float[] column;
            if (!columns.TryGetValue(name, out column))
            {
                throw new InvalidDataException("The PLY file has no property " + name);
            }
            return column;
        }
    }

    // UgpScenes Definition: GaussianSceneAsset loading, saving and the built in models
    public static class UgpScenes
    {
        private const double ShC0 = 0.28209479177387814;

        public static double SrgbToLinear(double x)
        {
            return x < 0.04045 ? x / 12.92 : Math.Pow((x + 0.055) / 1.055, 2.4);
        }

        // The closure of a material that has no emission and is defined by a roughness (load_principle_bsdf_closure)
        public static UgpClosure PrincipledClosure(UgpVector basecolor, double roughness, double metallic, double ior, double specularR0Multiplier, UgpVector emissive)
        {
            UgpClosure closure = new UgpClosure();
            closure.basecolor = basecolor;
            closure.roughness = roughness;
            closure.ax = closure.ay = roughness * roughness;
            closure.metallic = metallic;
            closure.ior = ior;
            closure.specularR0Multiplier = specularR0Multiplier;
            closure.specularTransmission = 0.0;
            closure.emissive = emissive;
            return closure;
        }

        private static bool IsEmissive(UgpVector emissive)
        {
            return emissive.x > 0.0 || emissive.y > 0.0 || emissive.z > 0.0;
        }

        // The lights of a converted asset: every emissive Gaussian
        public static void AddLights(UgpAsset asset)
        {
            for (int index = 0; index < asset.Count; ++index)
            {
                if (IsEmissive(asset.materials[index].closure.emissive))
                {
                    AddLight(asset, index);
                }
            }
        }

        // An emissive Gaussian is a light, and is fully opaque ("for now set emissive as fully opaque")
        private static void AddLight(UgpAsset asset, int index)
        {
            UgpGaussian gaussian = asset.gaussians[index];
            UgpClosure closure = asset.materials[index].closure;
            asset.lights.Add(new UgpLight(gaussian.mu, gaussian.quaternion.ToMatrix(), gaussian.scale, closure.emissive, index, UgpGaussian.BoundingEllipsoidScale));
            asset.materials[index].lightIndex = asset.lights.Count - 1;
            gaussian.intensityScale = 10000.0;
        }

        // GaussianSceneAsset::load_from_ply: the original 3DGS format or the unified (gsr_scene) format
        public static UgpAsset LoadPly(string path, UgpAlpha alpha, UgpVector rawScalar, UgpSimilarity transform, bool emissiveGaussiansAreLights = true)
        {
            string[] originalNames = { "x", "y", "z", "f_dc_0", "f_dc_1", "f_dc_2", "opacity", "scale_0", "scale_1", "scale_2", "rot_0", "rot_1", "rot_2", "rot_3" };
            string[] unifiedNames =
            {
                "x", "y", "z", "scale_0", "scale_1", "scale_2", "rot_0", "rot_1", "rot_2", "rot_3", "intensity_scale",
                "sggx_xx", "sggx_xy", "sggx_yy", "sggx_xz", "sggx_yz", "sggx_zz", "basecolor_r", "basecolor_g", "basecolor_b",
                "ax", "ay", "metallic", "ior", "specular_r0_mul", "specular_trans", "emissive_r", "emissive_g", "emissive_b"
            };
            HashSet<string> wanted = new HashSet<string>(originalNames);
            wanted.UnionWith(unifiedNames);
            UgpPlyFile file = UgpPlyFile.Read(path, wanted);
            bool unified = file.comments.Count > 0 && file.comments[0] == "gsr_scene";
            UgpAsset asset = new UgpAsset();
            float[] px = file.Column("x"), py = file.Column("y"), pz = file.Column("z");
            float[] rot0 = file.Column("rot_0"), rot1 = file.Column("rot_1"), rot2 = file.Column("rot_2"), rot3 = file.Column("rot_3");
            float[] scale0 = file.Column("scale_0"), scale1 = file.Column("scale_1"), scale2 = file.Column("scale_2");
            float[] opacity = null, dc0 = null, dc1 = null, dc2 = null;
            float[] intensity = null;
            if (!unified)
            {
                opacity = file.Column("opacity");
                dc0 = file.Column("f_dc_0");
                dc1 = file.Column("f_dc_1");
                dc2 = file.Column("f_dc_2");
            }
            else
            {
                intensity = file.Column("intensity_scale");
            }
            for (int index = 0; index < file.count; ++index)
            {
                UgpVector mu = new UgpVector(px[index], py[index], pz[index]);
                UgpVector scale;
                double magnitude;
                if (!unified)
                {
                    // sigmoid for the opacity and exp for the scale of 3DGS
                    magnitude = 1.0 / (1.0 + Math.Exp(-opacity[index])) * rawScalar.x;
                    scale = new UgpVector(Math.Exp(scale0[index]), Math.Exp(scale1[index]), Math.Exp(scale2[index]));
                }
                else
                {
                    magnitude = intensity[index];
                    scale = new UgpVector(scale0[index], scale1[index], scale2[index]);
                }
                UgpQuaternion q = new UgpQuaternion(rot0[index], rot1[index], rot2[index], rot3[index]).Normalized();
                if (transform != null)
                {
                    transform.ApplyToParameters(ref mu, ref q, ref scale);
                }
                asset.gaussians.Add(new UgpGaussian(mu, q, scale, magnitude, alpha));
                UgpMaterial material;
                if (!unified)
                {
                    // the conversion of the spherical harmonics of 3DGS to a colour (forward.cu of diff-gaussian-rasterization)
                    UgpVector color = new UgpVector(Math.Max(dc0[index] * ShC0 + 0.5, 0.0), Math.Max(dc1[index] * ShC0 + 0.5, 0.0), Math.Max(dc2[index] * ShC0 + 0.5, 0.0));
                    UgpClosure closure = new UgpClosure();
                    closure.basecolor = new UgpVector(SrgbToLinear(color.x), SrgbToLinear(color.y), SrgbToLinear(color.z));
                    closure.roughness = 1.0;
                    closure.ax = 1.0;
                    closure.ay = 1.0;
                    closure.metallic = 0.0;
                    closure.ior = 1.5;
                    closure.specularR0Multiplier = 0.5;
                    material = new UgpMaterial(UgpSggx.Default(), closure);
                }
                else
                {
                    UgpSggx sggx = new UgpSggx();
                    sggx.xx = file.Column("sggx_xx")[index];
                    sggx.xy = file.Column("sggx_xy")[index];
                    sggx.yy = file.Column("sggx_yy")[index];
                    sggx.xz = file.Column("sggx_xz")[index];
                    sggx.yz = file.Column("sggx_yz")[index];
                    sggx.zz = file.Column("sggx_zz")[index];
                    if (transform != null)
                    {
                        sggx = transform.ApplyToSggx(sggx);
                    }
                    UgpClosure closure = new UgpClosure();
                    closure.basecolor = new UgpVector(file.Column("basecolor_r")[index], file.Column("basecolor_g")[index], file.Column("basecolor_b")[index]);
                    closure.ax = file.Column("ax")[index];
                    closure.ay = file.Column("ay")[index];
                    closure.roughness = Math.Sqrt(0.5 * (closure.ax + closure.ay));
                    closure.metallic = file.Column("metallic")[index];
                    closure.ior = file.Column("ior")[index];
                    closure.specularR0Multiplier = file.Column("specular_r0_mul")[index];
                    closure.specularTransmission = file.Column("specular_trans")[index];
                    closure.emissive = new UgpVector(file.Column("emissive_r")[index] * rawScalar.x, file.Column("emissive_g")[index] * rawScalar.y, file.Column("emissive_b")[index] * rawScalar.z);
                    material = new UgpMaterial(sggx, closure);
                }
                asset.materials.Add(material);
            }
            if (unified && emissiveGaussiansAreLights)
            {
                // the lights are in the order of their Gaussians, which is the order that the released code sorts them to
                for (int index = 0; index < asset.gaussians.Count; ++index)
                {
                    if (IsEmissive(asset.materials[index].closure.emissive))
                    {
                        AddLight(asset, index);
                    }
                }
            }
            return asset;
        }

        // GaussianSceneAsset::save_to_ply: the unified format
        public static void SavePly(UgpAsset asset, string path)
        {
            string[] names =
            {
                "x", "y", "z", "scale_0", "scale_1", "scale_2", "rot_0", "rot_1", "rot_2", "rot_3", "intensity_scale",
                "sggx_xx", "sggx_xy", "sggx_yy", "sggx_xz", "sggx_yz", "sggx_zz", "basecolor_r", "basecolor_g", "basecolor_b",
                "ax", "ay", "metallic", "ior", "specular_r0_mul", "specular_trans", "emissive_r", "emissive_g", "emissive_b"
            };
            using (FileStream stream = new FileStream(path, FileMode.Create, FileAccess.Write))
            using (BinaryWriter writer = new BinaryWriter(stream))
            {
                StringBuilder header = new StringBuilder();
                header.Append("ply\nformat binary_little_endian 1.0\ncomment gsr_scene\n");
                header.Append("element vertex " + asset.Count.ToString(CultureInfo.InvariantCulture) + "\n");
                foreach (string name in names)
                {
                    header.Append("property float " + name + "\n");
                }
                header.Append("end_header\n");
                writer.Write(Encoding.ASCII.GetBytes(header.ToString()));
                for (int i = 0; i < asset.Count; ++i)
                {
                    UgpGaussian g = asset.gaussians[i];
                    UgpMaterial m = asset.materials[i];
                    float[] values =
                    {
                        (float)g.mu.x, (float)g.mu.y, (float)g.mu.z, (float)g.scale.x, (float)g.scale.y, (float)g.scale.z,
                        (float)g.quaternion.w, (float)g.quaternion.x, (float)g.quaternion.y, (float)g.quaternion.z, (float)g.intensityScale,
                        (float)m.sggx.xx, (float)m.sggx.xy, (float)m.sggx.yy, (float)m.sggx.xz, (float)m.sggx.yz, (float)m.sggx.zz,
                        (float)m.closure.basecolor.x, (float)m.closure.basecolor.y, (float)m.closure.basecolor.z,
                        (float)m.closure.ax, (float)m.closure.ay, (float)m.closure.metallic, (float)m.closure.ior,
                        (float)m.closure.specularR0Multiplier, (float)m.closure.specularTransmission,
                        (float)m.closure.emissive.x, (float)m.closure.emissive.y, (float)m.closure.emissive.z
                    };
                    foreach (float value in values)
                    {
                        writer.Write(value);
                    }
                }
            }
        }

        // The asset in another space: every Gaussian and every normal distribution is moved by the similarity (the lights are made again, unless the emission is that of a radiance field)
        public static UgpAsset Transform(UgpAsset asset, UgpSimilarity transform, bool emissiveGaussiansAreLights = true)
        {
            UgpAsset result = new UgpAsset();
            for (int i = 0; i < asset.Count; ++i)
            {
                UgpGaussian g = asset.gaussians[i];
                UgpVector mu = g.mu, scale = g.scale;
                UgpQuaternion q = g.quaternion;
                transform.ApplyToParameters(ref mu, ref q, ref scale);
                result.gaussians.Add(new UgpGaussian(mu, q, scale, g.intensityScale, g.alphaType));
                UgpMaterial m = asset.materials[i];
                result.materials.Add(new UgpMaterial(transform.ApplyToSggx(m.sggx), m.closure));
            }
            for (int i = 0; i < result.Count && emissiveGaussiansAreLights; ++i)
            {
                if (IsEmissive(result.materials[i].closure.emissive))
                {
                    AddLight(result, i);
                }
            }
            return result;
        }

        // The merge of a model into the asset (the lights of the model get the indices after those of the asset)
        public static void Append(UgpAsset asset, UgpAsset model)
        {
            int oldGaussians = asset.Count;
            int oldLights = asset.lights.Count;
            foreach (UgpLight light in model.lights)
            {
                model.materials[light.primitive].lightIndex += oldLights;
                light.primitive += oldGaussians;
            }
            asset.lights.AddRange(model.lights);
            asset.gaussians.AddRange(model.gaussians);
            asset.materials.AddRange(model.materials);
        }

        // create_random_scene
        public static UgpAsset CreateRandom(int count, UgpVector boundMin, UgpVector boundMax, double globalIntensityScale, UgpVector sggxDirection, double sggxSigma,
                                            bool sggxSurface, double alpha, double metallic, ulong seed)
        {
            UgpAsset asset = new UgpAsset();
            UgpRandom rng = new UgpRandom(seed, 54);
            UgpVector extent = boundMax - boundMin;
            for (int i = 0; i < count; ++i)
            {
                UgpVector mu = new UgpVector(boundMin.x + rng.Next() * extent.x, boundMin.y + rng.Next() * extent.y, boundMin.z + rng.Next() * extent.z);
                UgpVector scale = new UgpVector((0.001 + rng.Next() * (0.05 - 0.001)) * extent.x, (0.001 + rng.Next() * (0.05 - 0.001)) * extent.y,
                                                (0.001 + rng.Next() * (0.05 - 0.001)) * extent.z);
                double u = rng.Next(), v = rng.Next(), w = rng.Next();
                UgpQuaternion rotation = new UgpQuaternion(Math.Sqrt(1 - u) * Math.Sin(2 * Math.PI * v), Math.Sqrt(1 - u) * Math.Cos(2 * Math.PI * v),
                                                           Math.Sqrt(u) * Math.Sin(2 * Math.PI * w), Math.Sqrt(u) * Math.Cos(2 * Math.PI * w));
                double intensity = (0.05 + rng.Next() * (1.0 - 0.05)) * globalIntensityScale;
                asset.gaussians.Add(new UgpGaussian(mu, rotation, scale, intensity, UgpAlpha.Raw));
                UgpClosure closure = new UgpClosure();
                closure.basecolor = new UgpVector(rng.Next(), rng.Next(), rng.Next());
                closure.ax = alpha;
                closure.ay = alpha;
                closure.metallic = metallic;
                closure.ior = 1.5;
                closure.specularR0Multiplier = 0.5;
                UgpMaterial material = new UgpMaterial(UgpSggx.FromDirection(sggxDirection, sggxSigma, sggxSurface), closure);
                if (sggxSigma < 0.01)
                {
                    material.sggx = UgpSggx.FromDeltaNormal(sggxDirection);
                }
                asset.materials.Add(material);
            }
            return asset;
        }

        // create_ellipsoid_scene: the scale is the radius of the bounding ellipsoid
        public static UgpAsset CreateEllipsoid(UgpVector position, UgpQuaternion rotation, UgpVector scale, double magnitude, double sigma, UgpVector normal, UgpClosure closure)
        {
            UgpAsset asset = new UgpAsset();
            UgpQuaternion q = rotation.Normalized();
            scale = scale * UgpGaussian.BoundingEllipsoidScale;
            asset.gaussians.Add(new UgpGaussian(position, q, scale, magnitude, UgpAlpha.Raw));
            UgpSggx sggx = sigma == 0.0 ? UgpSggx.FromDeltaNormal(normal) : UgpSggx.FromDirection(normal, sigma, true);
            asset.materials.Add(new UgpMaterial(sggx, closure));
            if (IsEmissive(closure.emissive))
            {
                AddLight(asset, 0);
            }
            return asset;
        }

        // create_cylinder_scene: a cylinder along z made of segments
        public static UgpAsset CreateCylinder(double length, double radius, int segments, double magnitude, double sigma, UgpVector tangent, UgpClosure closure)
        {
            UgpAsset asset = new UgpAsset();
            UgpSggx sggx = UgpSggx.FromDirection(tangent, sigma, false);
            for (int i = 0; i < segments; ++i)
            {
                double t = (i + 0.5) / segments;
                UgpVector mu = new UgpVector(0.0, 0.0, -0.5 * length + t * length);
                UgpVector scale = new UgpVector(radius, radius, length / segments) * UgpGaussian.BoundingEllipsoidScale;
                asset.gaussians.Add(new UgpGaussian(mu, UgpQuaternion.Identity, scale, magnitude, UgpAlpha.Raw));
                asset.materials.Add(new UgpMaterial(sggx, closure));
            }
            return asset;
        }

        // ---------------------------------------------------------------------------------------------------------------------------------
        // The compressed asset .gsrc (gaussian_compress.cpp): 34 bytes a Gaussian, scalar quantisation of the geometry and vector quantisation of the
        // closure with a codebook. Every record is decoded when the file is read, with the transform of the model.
        // ---------------------------------------------------------------------------------------------------------------------------------

        private const uint GsrcMagic = 0x43525347u;
        private const uint GsrcVersion = 1u;
        private const int RecordStride = 34;
        private const int OffsetPosition = 0, OffsetRotation = 9, OffsetScale = 13, OffsetIntensity = 19, OffsetSggx = 23, OffsetBasecolor = 29, OffsetClosure = 32, OffsetFlags = 33;
        private const byte FlagDeltaSggx = 1, FlagAlphaScale = 2, FlagEmissive = 4;
        private const uint U24Max = 0xFFFFFFu;

        private static uint QuantizeUnorm(double x, uint levelsMinusOne)
        {
            x = Math.Min(Math.Max(x, 0.0), 1.0);
            return (uint)Math.Round(x * levelsMinusOne, MidpointRounding.AwayFromZero);
        }

        private static double DequantizeUnorm(uint q, uint levelsMinusOne)
        {
            return (double)q / levelsMinusOne;
        }

        private static void WriteU24(byte[] p, int offset, uint v)
        {
            p[offset] = (byte)(v & 0xFF);
            p[offset + 1] = (byte)((v >> 8) & 0xFF);
            p[offset + 2] = (byte)((v >> 16) & 0xFF);
        }

        private static uint ReadU24(byte[] p, int offset)
        {
            return (uint)p[offset] | ((uint)p[offset + 1] << 8) | ((uint)p[offset + 2] << 16);
        }

        private static uint PackQuaternion(UgpQuaternion q)
        {
            double[] c = { q.w, q.x, q.y, q.z };
            double n = Math.Sqrt(c[0] * c[0] + c[1] * c[1] + c[2] * c[2] + c[3] * c[3]);
            if (n > 0.0)
            {
                for (int i = 0; i < 4; ++i)
                {
                    c[i] /= n;
                }
            }
            int largest = 0;
            for (int i = 1; i < 4; ++i)
            {
                if (Math.Abs(c[i]) > Math.Abs(c[largest]))
                {
                    largest = i;
                }
            }
            if (c[largest] < 0.0)
            {
                for (int i = 0; i < 4; ++i)
                {
                    c[i] = -c[i];
                }
            }
            const double scale = 0.70710678;
            uint packed = (uint)largest;
            for (int i = 0; i < 4; ++i)
            {
                if (i == largest)
                {
                    continue;
                }
                double v = c[i] / scale;
                uint sign = v < 0.0 ? 1u : 0u;
                uint magnitude = QuantizeUnorm(Math.Min(Math.Abs(v), 1.0), 511);
                packed = (packed << 10) | (sign << 9) | magnitude;
            }
            return packed;
        }

        private static UgpQuaternion UnpackQuaternion(uint packed)
        {
            int largest = (int)(packed >> 30);
            int[] order = new int[3];
            int oi = 0;
            for (int i = 0; i < 4; ++i)
            {
                if (i != largest)
                {
                    order[oi++] = i;
                }
            }
            const double scale = 0.70710678;
            double[] c = new double[4];
            double sumSquares = 0.0;
            for (int k = 2; k >= 0; --k)
            {
                uint magnitude = packed & 0x1FFu;
                uint sign = (packed >> 9) & 1u;
                packed >>= 10;
                double v = DequantizeUnorm(magnitude, 511) * scale;
                if (sign != 0)
                {
                    v = -v;
                }
                c[order[k]] = v;
                sumSquares += v * v;
            }
            c[largest] = Math.Sqrt(Math.Max(0.0, 1.0 - sumSquares));
            return new UgpQuaternion(c[0], c[1], c[2], c[3]).Normalized();
        }

        // The 9 dimensional vector of the closure that the codebook quantises
        private static double[] ClosureVector(UgpClosure c)
        {
            return new double[] { c.ax, c.ay, c.metallic, c.ior, c.specularR0Multiplier, c.specularTransmission, c.emissive.x, c.emissive.y, c.emissive.z };
        }

        private static double SquaredDistance(double[] a, double[] b)
        {
            double s = 0.0;
            for (int d = 0; d < a.Length; ++d)
            {
                double e = a[d] - b[d];
                s += e * e;
            }
            return s;
        }

        // Lloyd k-means with the seeding of k-means++ over the standardised vectors
        private static void KMeans(List<double[]> data, int k, int iterations, out List<double[]> codebook, out int[] assignment)
        {
            const int dimension = 9;
            int n = data.Count;
            assignment = new int[n];
            codebook = new List<double[]>();
            if (n == 0)
            {
                return;
            }
            if (k >= n)
            {
                codebook.AddRange(data);
                for (int i = 0; i < n; ++i)
                {
                    assignment[i] = i;
                }
                return;
            }
            double[] mean = new double[dimension], deviation = new double[dimension];
            foreach (double[] p in data)
            {
                for (int d = 0; d < dimension; ++d)
                {
                    mean[d] += p[d];
                }
            }
            for (int d = 0; d < dimension; ++d)
            {
                mean[d] /= n;
            }
            foreach (double[] p in data)
            {
                for (int d = 0; d < dimension; ++d)
                {
                    double e = p[d] - mean[d];
                    deviation[d] += e * e;
                }
            }
            for (int d = 0; d < dimension; ++d)
            {
                deviation[d] = Math.Sqrt(deviation[d] / n);
                if (deviation[d] < 1e-8)
                {
                    deviation[d] = 1.0;
                }
            }
            double[][] x = new double[n][];
            for (int i = 0; i < n; ++i)
            {
                x[i] = new double[dimension];
                for (int d = 0; d < dimension; ++d)
                {
                    x[i][d] = (data[i][d] - mean[d]) / deviation[d];
                }
            }
            UgpRandom rng = new UgpRandom(0x9e3779b9ul, 54);
            double[][] centres = new double[k][];
            centres[0] = (double[])x[rng.NextUInt() % n].Clone();
            double[] squaredDistances = new double[n];
            for (int i = 0; i < n; ++i)
            {
                squaredDistances[i] = SquaredDistance(x[i], centres[0]);
            }
            for (int c = 1; c < k; ++c)
            {
                double sum = 0.0;
                for (int i = 0; i < n; ++i)
                {
                    sum += squaredDistances[i];
                }
                if (sum <= 0.0)
                {
                    for (int c2 = c; c2 < k; ++c2)
                    {
                        centres[c2] = (double[])x[rng.NextUInt() % n].Clone();
                    }
                    break;
                }
                double target = rng.Next() * sum;
                double accumulated = 0.0;
                int pick = n - 1;
                for (int i = 0; i < n; ++i)
                {
                    accumulated += squaredDistances[i];
                    if (accumulated >= target)
                    {
                        pick = i;
                        break;
                    }
                }
                centres[c] = (double[])x[pick].Clone();
                for (int i = 0; i < n; ++i)
                {
                    squaredDistances[i] = Math.Min(squaredDistances[i], SquaredDistance(x[i], centres[c]));
                }
            }
            for (int iteration = 0; iteration < iterations; ++iteration)
            {
                bool changed = false;
                for (int i = 0; i < n; ++i)
                {
                    int best = 0;
                    double bestDistance = double.MaxValue;
                    for (int c = 0; c < k; ++c)
                    {
                        double distance = SquaredDistance(x[i], centres[c]);
                        if (distance < bestDistance)
                        {
                            bestDistance = distance;
                            best = c;
                        }
                    }
                    if (assignment[i] != best)
                    {
                        assignment[i] = best;
                        changed = true;
                    }
                }
                double[][] accumulation = new double[k][];
                int[] counts = new int[k];
                for (int c = 0; c < k; ++c)
                {
                    accumulation[c] = new double[dimension];
                }
                for (int i = 0; i < n; ++i)
                {
                    int c = assignment[i];
                    for (int d = 0; d < dimension; ++d)
                    {
                        accumulation[c][d] += x[i][d];
                    }
                    ++counts[c];
                }
                for (int c = 0; c < k; ++c)
                {
                    if (counts[c] > 0)
                    {
                        for (int d = 0; d < dimension; ++d)
                        {
                            centres[c][d] = accumulation[c][d] / counts[c];
                        }
                    }
                    else
                    {
                        centres[c] = (double[])x[rng.NextUInt() % n].Clone();
                    }
                }
                if (!changed && iteration > 0)
                {
                    break;
                }
            }
            for (int i = 0; i < n; ++i)
            {
                int best = 0;
                double bestDistance = double.MaxValue;
                for (int c = 0; c < k; ++c)
                {
                    double distance = SquaredDistance(x[i], centres[c]);
                    if (distance < bestDistance)
                    {
                        bestDistance = distance;
                        best = c;
                    }
                }
                assignment[i] = best;
            }
            for (int c = 0; c < k; ++c)
            {
                double[] entry = new double[dimension];
                for (int d = 0; d < dimension; ++d)
                {
                    entry[d] = centres[c][d] * deviation[d] + mean[d];
                }
                codebook.Add(entry);
            }
        }

        // compress_gaussian_asset
        public static void WriteGsrc(UgpAsset asset, string path, int codebookSize)
        {
            int n = asset.Count;
            if (n == 0)
            {
                throw new ArgumentException("Cannot compress an empty scene.");
            }
            UgpVector boundMin = new UgpVector(double.MaxValue, double.MaxValue, double.MaxValue), boundMax = new UgpVector(double.MinValue, double.MinValue, double.MinValue);
            double logMin = double.MaxValue, logMax = -double.MaxValue;
            for (int i = 0; i < n; ++i)
            {
                UgpGaussian g = asset.gaussians[i];
                boundMin = new UgpVector(Math.Min(boundMin.x, g.mu.x), Math.Min(boundMin.y, g.mu.y), Math.Min(boundMin.z, g.mu.z));
                boundMax = new UgpVector(Math.Max(boundMax.x, g.mu.x), Math.Max(boundMax.y, g.mu.y), Math.Max(boundMax.z, g.mu.z));
                for (int d = 0; d < 3; ++d)
                {
                    double ls = Math.Log(Math.Max(g.scale[d], 1e-20));
                    logMin = Math.Min(logMin, ls);
                    logMax = Math.Max(logMax, ls);
                }
            }
            if (!(logMin <= logMax))
            {
                logMin = logMax = 0.0;
            }
            double sigmaMax = 0.0;
            for (int i = 0; i < n; ++i)
            {
                UgpSggx s = asset.materials[i].sggx;
                if (!s.IsDelta())
                {
                    sigmaMax = Math.Max(sigmaMax, Math.Sqrt(Math.Max(s.xx, 0.0)));
                    sigmaMax = Math.Max(sigmaMax, Math.Sqrt(Math.Max(s.yy, 0.0)));
                    sigmaMax = Math.Max(sigmaMax, Math.Sqrt(Math.Max(s.zz, 0.0)));
                }
            }
            if (sigmaMax <= 0.0)
            {
                sigmaMax = 1.0;
            }
            List<double[]> closures = new List<double[]>(n);
            for (int i = 0; i < n; ++i)
            {
                closures.Add(ClosureVector(asset.materials[i].closure));
            }
            List<double[]> codebook;
            int[] assignment;
            KMeans(closures, Math.Min(Math.Min(codebookSize, n), 256), 25, out codebook, out assignment);
            byte[] records = new byte[(long)n * RecordStride];
            for (int i = 0; i < n; ++i)
            {
                UgpGaussian g = asset.gaussians[i];
                UgpMaterial m = asset.materials[i];
                byte[] record = new byte[RecordStride];
                UgpVector extent = boundMax - boundMin;
                for (int d = 0; d < 3; ++d)
                {
                    double t = extent[d] > 0.0 ? (g.mu[d] - boundMin[d]) / extent[d] : 0.0;
                    WriteU24(record, OffsetPosition + 3 * d, QuantizeUnorm(t, U24Max));
                }
                BinaryPrimitives.WriteUInt32LittleEndian(new Span<byte>(record, OffsetRotation, 4), PackQuaternion(g.quaternion));
                double range = logMax - logMin;
                for (int d = 0; d < 3; ++d)
                {
                    double ls = Math.Log(Math.Max(g.scale[d], 1e-20));
                    double t = range > 0.0 ? (ls - logMin) / range : 0.0;
                    BinaryPrimitives.WriteUInt16LittleEndian(new Span<byte>(record, OffsetScale + 2 * d, 2), (ushort)QuantizeUnorm(t, 65535));
                }
                BinaryPrimitives.WriteSingleLittleEndian(new Span<byte>(record, OffsetIntensity, 4), (float)g.intensityScale);
                byte flags = 0;
                if (m.sggx.IsDelta())
                {
                    double u, v;
                    UgpSphereMapping.SphereToSquare(m.sggx.DeltaNormal().Normalized(), out u, out v);
                    WriteU24(record, OffsetSggx, QuantizeUnorm(u, U24Max));
                    WriteU24(record, OffsetSggx + 3, QuantizeUnorm(v, U24Max));
                    flags |= FlagDeltaSggx;
                }
                else
                {
                    double sx = Math.Sqrt(Math.Max(m.sggx.xx, 0.0)), sy = Math.Sqrt(Math.Max(m.sggx.yy, 0.0)), sz = Math.Sqrt(Math.Max(m.sggx.zz, 0.0));
                    double inverseSigmaMax = sigmaMax > 0.0 ? 1.0 / sigmaMax : 0.0;
                    record[OffsetSggx] = (byte)QuantizeUnorm(sx * inverseSigmaMax, 255);
                    record[OffsetSggx + 1] = (byte)QuantizeUnorm(sy * inverseSigmaMax, 255);
                    record[OffsetSggx + 2] = (byte)QuantizeUnorm(sz * inverseSigmaMax, 255);
                    Func<double, double, double, double> correlation = delegate (double sij, double si, double sj)
                    {
                        double denominator = si * sj;
                        return denominator > 1e-12 ? Math.Min(Math.Max(sij / denominator, -1.0), 1.0) : 0.0;
                    };
                    record[OffsetSggx + 3] = (byte)QuantizeUnorm(0.5 * (correlation(m.sggx.xy, sx, sy) + 1.0), 255);
                    record[OffsetSggx + 4] = (byte)QuantizeUnorm(0.5 * (correlation(m.sggx.xz, sx, sz) + 1.0), 255);
                    record[OffsetSggx + 5] = (byte)QuantizeUnorm(0.5 * (correlation(m.sggx.yz, sy, sz) + 1.0), 255);
                }
                record[OffsetBasecolor] = (byte)QuantizeUnorm(m.closure.basecolor.x, 255);
                record[OffsetBasecolor + 1] = (byte)QuantizeUnorm(m.closure.basecolor.y, 255);
                record[OffsetBasecolor + 2] = (byte)QuantizeUnorm(m.closure.basecolor.z, 255);
                record[OffsetClosure] = (byte)assignment[i];
                if (g.alphaType == UgpAlpha.Scale)
                {
                    flags |= FlagAlphaScale;
                }
                if (IsEmissive(m.closure.emissive))
                {
                    flags |= FlagEmissive;
                }
                record[OffsetFlags] = flags;
                Array.Copy(record, 0, records, (long)i * RecordStride, RecordStride);
            }
            using (FileStream stream = new FileStream(path, FileMode.Create, FileAccess.Write))
            using (BinaryWriter writer = new BinaryWriter(stream))
            {
                writer.Write(GsrcMagic);
                writer.Write(GsrcVersion);
                writer.Write((uint)n);
                writer.Write((uint)codebook.Count);
                writer.Write((uint)RecordStride);
                writer.Write(24u);
                for (int d = 0; d < 3; ++d)
                {
                    writer.Write((float)boundMin[d]);
                }
                for (int d = 0; d < 3; ++d)
                {
                    writer.Write((float)boundMax[d]);
                }
                writer.Write((float)logMin);
                writer.Write((float)logMax);
                writer.Write((float)sigmaMax);
                writer.Write(0u);
                foreach (double[] entry in codebook)
                {
                    for (int d = 0; d < 9; ++d)
                    {
                        writer.Write((float)entry[d]);
                    }
                }
                writer.Write(records);
            }
        }

        // CompressedGaussianStore::read and its decode of every record, with the transform of the model (decode_gaussian_xform and
        // decode_material_xform); the emissive Gaussians become lights in the order of their records
        public static UgpAsset LoadGsrc(string path, UgpSimilarity transform)
        {
            byte[] data = File.ReadAllBytes(path);
            int position = 0;
            Func<uint> readUInt = delegate ()
            {
                uint value = BinaryPrimitives.ReadUInt32LittleEndian(new ReadOnlySpan<byte>(data, position, 4));
                position += 4;
                return value;
            };
            Func<double> readFloat = delegate ()
            {
                double value = BinaryPrimitives.ReadSingleLittleEndian(new ReadOnlySpan<byte>(data, position, 4));
                position += 4;
                return value;
            };
            if (readUInt() != GsrcMagic)
            {
                throw new InvalidDataException("Not a .gsrc file (bad magic).");
            }
            if (readUInt() != GsrcVersion)
            {
                throw new InvalidDataException("Unsupported .gsrc version.");
            }
            int records = (int)readUInt();
            int codebookCount = (int)readUInt();
            if (readUInt() != RecordStride)
            {
                throw new InvalidDataException("Unexpected .gsrc record stride.");
            }
            readUInt();
            UgpVector boundMin = new UgpVector(readFloat(), readFloat(), readFloat());
            UgpVector boundMax = new UgpVector(readFloat(), readFloat(), readFloat());
            double logMin = readFloat(), logMax = readFloat(), sigmaMax = readFloat();
            readUInt();
            double[][] codebook = new double[codebookCount][];
            for (int c = 0; c < codebookCount; ++c)
            {
                codebook[c] = new double[9];
                for (int d = 0; d < 9; ++d)
                {
                    codebook[c][d] = readFloat();
                }
            }
            UgpAsset asset = new UgpAsset();
            for (int i = 0; i < records; ++i)
            {
                int r = position + i * RecordStride;
                UgpVector mu = new UgpVector(0, 0, 0);
                for (int d = 0; d < 3; ++d)
                {
                    double t = DequantizeUnorm(ReadU24(data, r + OffsetPosition + 3 * d), U24Max);
                    mu[d] = boundMin[d] + t * (boundMax[d] - boundMin[d]);
                }
                UgpQuaternion q = UnpackQuaternion(BinaryPrimitives.ReadUInt32LittleEndian(new ReadOnlySpan<byte>(data, r + OffsetRotation, 4)));
                UgpVector scale = new UgpVector(0, 0, 0);
                for (int d = 0; d < 3; ++d)
                {
                    double t = DequantizeUnorm(BinaryPrimitives.ReadUInt16LittleEndian(new ReadOnlySpan<byte>(data, r + OffsetScale + 2 * d, 2)), 65535);
                    scale[d] = Math.Exp(logMin + t * (logMax - logMin));
                }
                double intensity = BinaryPrimitives.ReadSingleLittleEndian(new ReadOnlySpan<byte>(data, r + OffsetIntensity, 4));
                byte flags = data[r + OffsetFlags];
                UgpAlpha alpha = (flags & FlagAlphaScale) != 0 ? UgpAlpha.Scale : UgpAlpha.Raw;
                UgpSggx sggx = new UgpSggx();
                if ((flags & FlagDeltaSggx) != 0)
                {
                    double u = DequantizeUnorm(ReadU24(data, r + OffsetSggx), U24Max);
                    double v = DequantizeUnorm(ReadU24(data, r + OffsetSggx + 3), U24Max);
                    sggx = UgpSggx.FromDeltaNormal(UgpSphereMapping.SquareToSphere(u, v));
                }
                else
                {
                    double sx = DequantizeUnorm(data[r + OffsetSggx], 255) * sigmaMax;
                    double sy = DequantizeUnorm(data[r + OffsetSggx + 1], 255) * sigmaMax;
                    double sz = DequantizeUnorm(data[r + OffsetSggx + 2], 255) * sigmaMax;
                    double rxy = DequantizeUnorm(data[r + OffsetSggx + 3], 255) * 2.0 - 1.0;
                    double rxz = DequantizeUnorm(data[r + OffsetSggx + 4], 255) * 2.0 - 1.0;
                    double ryz = DequantizeUnorm(data[r + OffsetSggx + 5], 255) * 2.0 - 1.0;
                    sggx.xx = sx * sx;
                    sggx.yy = sy * sy;
                    sggx.zz = sz * sz;
                    sggx.xy = rxy * sx * sy;
                    sggx.xz = rxz * sx * sz;
                    sggx.yz = ryz * sy * sz;
                }
                double[] entry = codebook[data[r + OffsetClosure]];
                UgpClosure closure = new UgpClosure();
                closure.basecolor = new UgpVector(DequantizeUnorm(data[r + OffsetBasecolor], 255), DequantizeUnorm(data[r + OffsetBasecolor + 1], 255),
                                                  DequantizeUnorm(data[r + OffsetBasecolor + 2], 255));
                closure.ax = entry[0];
                closure.ay = entry[1];
                closure.roughness = Math.Sqrt(0.5 * (entry[0] + entry[1]));
                closure.metallic = entry[2];
                closure.ior = entry[3];
                closure.specularR0Multiplier = entry[4];
                closure.specularTransmission = entry[5];
                closure.emissive = new UgpVector(entry[6], entry[7], entry[8]);
                if (transform != null)
                {
                    transform.ApplyToParameters(ref mu, ref q, ref scale);
                    sggx = transform.ApplyToSggx(sggx);
                }
                asset.gaussians.Add(new UgpGaussian(mu, q, scale, intensity, alpha));
                UgpMaterial material = new UgpMaterial(sggx, closure);
                asset.materials.Add(material);
                if ((flags & FlagEmissive) != 0)
                {
                    asset.lights.Add(new UgpLight(mu, q.ToMatrix(), scale, closure.emissive, i, UgpGaussian.BoundingEllipsoidScale));
                    material.lightIndex = asset.lights.Count - 1;
                }
            }
            return asset;
        }
    }
}
