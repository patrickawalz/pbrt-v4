// (not in pbrt-v4) shapes_solids.cs
//
// Closed solids with an exact ray intersection, exact normals and (u, v), and sampling by solid angle wherever a closed form exists:
//
//   Shape "box"             "float hx" "float hy" "float hz"                                the half sides
//   Shape "hemisphere"      "float radius"                                                  the dome above z = 0 and its base disk
//   Shape "sphericalcap"    "float radius" "float height"                                   the cap of a sphere of that radius, base at z = 0, apex at z = height (0 < height < 2 radius)
//   Shape "ellipsoid"       "float rx" "float ry" "float rz"                                the semi-axes
//   Shape "spheroid"        "float radius" "float halfheight"                               the equatorial radius and the polar semi-axis (the axis is z)
//   Shape "frustum"         "float radius0" "float radius1" "float halfheight"              the radii at z = -halfheight and z = +halfheight (a radius of 0 is a cone)
//   Shape "tube"            "float outerradius" "float innerradius" "float halfheight"      a cylinder with a hole through it
//   Shape "capsule"         "float radius" "float halfheight"                               a cylinder of that half height with a hemisphere on each end
//   Shape "ellipticcylinder" "float rx" "float ry" "float halfheight"
//   Shape "wedge"           "string base" "cylinder" | "sphere"  "float radius" "float halfheight" "float phimax"   the part of the cylinder or sphere with 0 <= phi <= phimax
//   Shape "lens"            "float radius" "float halfthickness"                            two spherical caps on a common rim of that radius, each of that height
//   Shape "roundcone"       "float radius0" "float radius1" "float length"                  two spheres (centers at z = 0 and z = length) and the cone tangent to both
//
// Every solid but the ellipsoid and the spheroid is a ClosedSolid: its faces are the quadrics and rectangles that already exist (a Sphere zone, a Cylinder,
// a Disk, a Cone, a Rectangle), oriented so that the normals point out of the solid. A face keeps its own (u, v) in [0, 1]^2 (a sphere zone and a disk the
// RenderMan (u, v), a rectangle the corners (0, 0), (1, 0), (1, 1), (0, 1) in order). The ellipsoid and the spheroid are one Sphere under an affine transform.
//
// Sampling by solid angle. A face is sampled by solid angle as it is on its own (a rectangle: the spherical rectangle of Urena et al.; a whole disk: the
// mappings of Guillen et al.; a whole cylinder: the meridian table of shapes_cylinder_sampling.cs; a sphere, and a zone of at least half of one: the cone of the
// sphere with the points outside the zone rejected; an ellipsoid: the cone of the unit sphere with the density of the directions carried back; any other face
// by area, converted). The solid picks a face with the probability proportional to an estimate of the solid angle that the face subtends (a plane face that
// the reference point is behind subtends none and is never picked: a flat face is seen from its front only), and the density of a sample is the probability of
// its face times the density of the face. The estimate only decides how often a face is picked; the density is exact.
//
// PDF(ctx, wi) is the density of the point at which the ray along wi first meets the solid: the probability of the face that the ray meets first times the
// density of that face. A point of a face that lies behind another face of the solid has no density: it is not seen, and a sample of it is occluded.

using System;
using System.Collections.Generic;

namespace pbrt
{
    // A face of a ClosedSolid
    public sealed unsafe class SolidFace
    {
        public Shape shape;
        public bool planar;
        public Point3f planePoint;      // render space, planar faces only
        public Vector3f planeNormal;    // the unit normal out of the solid, planar faces only
        public Float area;
        public Point3f center;          // the center of the bounds, for the estimate of the solid angle of a face that is not planar
    }

    public sealed unsafe class ClosedSolid : Shape
    {
        private const int MaxFaces = 8;

        private readonly string description;
        private readonly SolidFace[] faces;
        private readonly bool twoSided;
        private readonly Float totalArea;
        private readonly Bounds3f bounds;

        public ClosedSolid(string description, List<SolidFace> faceList, bool twoSided)
        {
            if (faceList.Count == 0 || faceList.Count > MaxFaces)
            {
                throw new ArgumentException("ClosedSolid: " + description + " has " + faceList.Count + " faces.");
            }
            this.description = description;
            this.faces = faceList.ToArray();
            this.twoSided = twoSided;
            Float sum = 0;
            Bounds3f all = faces[0].shape.Bounds();
            for (int i = 0; i < faces.Length; ++i)
            {
                faces[i].area = faces[i].shape.Area();
                Bounds3f faceBounds = faces[i].shape.Bounds();
                faces[i].center = new Point3f(0.5f * (faceBounds.pMin.x + faceBounds.pMax.x), 0.5f * (faceBounds.pMin.y + faceBounds.pMax.y),
                                              0.5f * (faceBounds.pMin.z + faceBounds.pMax.z));
                all = Union(all, faceBounds);
                sum += faces[i].area;
            }
            totalArea = sum;
            bounds = all;
        }

        public int FaceCount
        {
            get { return faces.Length; }
        }

        public Shape Face(int index)
        {
            return faces[index].shape;
        }

        public override string ToString()
        {
            return StringPrintf("[ ClosedSolid %s faces: %d area: %f ]", description, faces.Length, totalArea);
        }

        public override Bounds3f Bounds()
        {
            return bounds;
        }

        public override DirectionCone NormalBounds()
        {
            return DirectionCone.EntireSphere();
        }

        public override Float Area()
        {
            return totalArea;
        }

        public override pstd.optional<ShapeIntersection> Intersect(Ray ray, Float tMax = Infinity)
        {
            pstd.optional<ShapeIntersection> best = default;
            for (int i = 0; i < faces.Length; ++i)
            {
                pstd.optional<ShapeIntersection> hit = faces[i].shape.Intersect(ray, tMax);
                if (hit)
                {
                    best = hit;
                    tMax = hit.value().tHit;
                }
            }
            return best;
        }

        public override bool IntersectP(Ray ray, Float tMax = Infinity)
        {
            for (int i = 0; i < faces.Length; ++i)
            {
                if (faces[i].shape.IntersectP(ray, tMax))
                {
                    return true;
                }
            }
            return false;
        }

        // The face that the ray meets first, -1 if none
        private int FirstFace(Ray ray)
        {
            Float tMax = Infinity;
            int first = -1;
            for (int i = 0; i < faces.Length; ++i)
            {
                pstd.optional<ShapeIntersection> hit = faces[i].shape.Intersect(ray, tMax);
                if (hit)
                {
                    tMax = hit.value().tHit;
                    first = i;
                }
            }
            return first;
        }

        // The estimate of the solid angle of a face from p that decides how often it is picked (zero only where the face cannot be seen)
        private Float FaceWeight(int index, Point3f p)
        {
            SolidFace face = faces[index];
            if (face.planar)
            {
                Vector3f toPoint = p - face.planePoint;
                Float distanceSquared = LengthSquared(toPoint);
                if (!(distanceSquared > 0))
                {
                    return 0;
                }
                Float cosTheta = Dot(face.planeNormal, toPoint) / std.sqrt(distanceSquared);
                if (twoSided)
                {
                    cosTheta = std.abs(cosTheta);
                }
                if (!(cosTheta > 0))
                {
                    return 0;
                }
                return face.area * cosTheta / (distanceSquared + face.area);
            }
            return 0.5f * face.area / (DistanceSquared(p, face.center) + face.area);
        }

        // The weights of all faces from p; returns their sum
        private Float FaceWeights(Point3f p, Float* weights)
        {
            Float sum = 0;
            for (int i = 0; i < faces.Length; ++i)
            {
                weights[i] = FaceWeight(i, p);
                sum += weights[i];
            }
            return sum;
        }

        public override pstd.optional<ShapeSample> Sample(ShapeSampleContext ctx, Point2f u)
        {
            Float* weights = stackalloc Float[MaxFaces];
            Float sum = FaceWeights(ctx.p(), weights);
            if (!(sum > 0))
            {
                return default;
            }
            Float target = u[0] * sum;
            int chosen = faces.Length - 1;
            Float before = 0;
            for (int i = 0; i < faces.Length; ++i)
            {
                if (weights[i] > 0 && target < before + weights[i])
                {
                    chosen = i;
                    break;
                }
                before += weights[i];
            }
            while (weights[chosen] <= 0 && chosen > 0)
            {
                --chosen;
            }
            Float remapped = Clamp((target - before) / weights[chosen], 0, FloatOneMinusEpsilon);
            pstd.optional<ShapeSample> sample = faces[chosen].shape.Sample(ctx, new Point2f(remapped, u[1]));
            if (!sample)
            {
                return default;
            }
            sample.Ref().pdf *= weights[chosen] / sum;
            return sample;
        }

        public override Float PDF(ShapeSampleContext ctx, Vector3f wi)
        {
            int first = FirstFace(ctx.SpawnRay(wi));
            if (first < 0)
            {
                return 0;
            }
            Float* weights = stackalloc Float[MaxFaces];
            Float sum = FaceWeights(ctx.p(), weights);
            if (!(sum > 0) || !(weights[first] > 0))
            {
                return 0;
            }
            Float pdf = faces[first].shape.PDF(ctx, wi) * weights[first] / sum;
            return (IsInf(pdf) || IsNaN(pdf)) ? 0 : pdf;
        }

        // Sampling by area: a face with the probability of its area, then the face by area
        public override pstd.optional<ShapeSample> Sample(Point2f u)
        {
            Float target = u[0] * totalArea;
            int chosen = faces.Length - 1;
            Float before = 0;
            for (int i = 0; i < faces.Length; ++i)
            {
                if (target < before + faces[i].area)
                {
                    chosen = i;
                    break;
                }
                before += faces[i].area;
            }
            Float remapped = Clamp((target - before) / faces[chosen].area, 0, FloatOneMinusEpsilon);
            pstd.optional<ShapeSample> sample = faces[chosen].shape.Sample(new Point2f(remapped, u[1]));
            if (!sample)
            {
                return default;
            }
            sample.Ref().pdf *= faces[chosen].area / totalArea;
            return sample;
        }

        // The density per unit area of Sample(u) at a point of the surface: the face that holds the point is found by a ray from just outside it
        public override Float PDF(Interaction intr)
        {
            Vector3f diagonal = bounds.pMax - bounds.pMin;
            Float offset = 1e-3f * Length(diagonal);
            Vector3f inward = new Vector3f(-intr.n.x, -intr.n.y, -intr.n.z);
            Point3f origin = intr.p() + offset * new Vector3f(intr.n.x, intr.n.y, intr.n.z);
            Ray probe = new Ray(origin, inward);
            Float tMax = 2 * offset;
            int found = -1;
            for (int i = 0; i < faces.Length; ++i)
            {
                pstd.optional<ShapeIntersection> hit = faces[i].shape.Intersect(probe, tMax);
                if (hit)
                {
                    tMax = hit.value().tHit;
                    found = i;
                }
            }
            if (found < 0)
            {
                return 1 / totalArea;
            }
            return faces[found].shape.PDF(intr) * faces[found].area / totalArea;
        }

        // The names of the shapes of this file that are a ClosedSolid or an affine sphere
        public static bool IsSolid(string name)
        {
            switch (name)
            {
                case "box":
                case "hemisphere":
                case "sphericalcap":
                case "ellipsoid":
                case "spheroid":
                case "frustum":
                case "tube":
                case "capsule":
                case "ellipticcylinder":
                case "wedge":
                case "lens":
                case "roundcone":
                    return true;
                default:
                    return false;
            }
        }

        public static Shape Create(string name, Transform renderFromObject, Transform objectFromRender, bool reverseOrientation,
                                   ParameterDictionary parameters, FileLoc loc, Allocator alloc)
        {
            switch (name)
            {
                case "box":
                {
                    Float hx = Positive(parameters.GetOneFloat("hx", 1), name, "hx", loc);
                    Float hy = Positive(parameters.GetOneFloat("hy", 1), name, "hy", loc);
                    Float hz = Positive(parameters.GetOneFloat("hz", 1), name, "hz", loc);
                    SolidBuilder builder = new SolidBuilder(renderFromObject, reverseOrientation, alloc);
                    builder.AddFace(new Point3f(hx, -hy, -hz), new Vector3f(0, 2 * hy, 0), new Vector3f(0, 0, 2 * hz));
                    builder.AddFace(new Point3f(-hx, -hy, -hz), new Vector3f(0, 0, 2 * hz), new Vector3f(0, 2 * hy, 0));
                    builder.AddFace(new Point3f(-hx, hy, -hz), new Vector3f(0, 0, 2 * hz), new Vector3f(2 * hx, 0, 0));
                    builder.AddFace(new Point3f(-hx, -hy, -hz), new Vector3f(2 * hx, 0, 0), new Vector3f(0, 0, 2 * hz));
                    builder.AddFace(new Point3f(-hx, -hy, hz), new Vector3f(2 * hx, 0, 0), new Vector3f(0, 2 * hy, 0));
                    builder.AddFace(new Point3f(-hx, -hy, -hz), new Vector3f(0, 2 * hy, 0), new Vector3f(2 * hx, 0, 0));
                    return builder.Finish("box");
                }
                case "hemisphere":
                {
                    Float radius = Positive(parameters.GetOneFloat("radius", 1), name, "radius", loc);
                    SolidBuilder builder = new SolidBuilder(renderFromObject, reverseOrientation, alloc);
                    builder.AddSphereZone(radius, 0, radius, 360, 0);
                    builder.AddDisk(0, radius, 0, 360, true);
                    return builder.Finish("hemisphere");
                }
                case "sphericalcap":
                {
                    Float radius = Positive(parameters.GetOneFloat("radius", 1), name, "radius", loc);
                    Float height = parameters.GetOneFloat("height", radius);
                    if (!(height > 0 && height < 2 * radius))
                    {
                        ErrorExit(loc, "sphericalcap: \"height\" must be between 0 and 2 radius.");
                    }
                    Float baseRadius = std.sqrt(height * (2 * radius - height));
                    SolidBuilder builder = new SolidBuilder(renderFromObject, reverseOrientation, alloc);
                    builder.AddSphereZone(radius, radius - height, radius, 360, height - radius);
                    builder.AddDisk(0, baseRadius, 0, 360, true);
                    return builder.Finish("sphericalcap");
                }
                case "ellipsoid":
                {
                    Float rx = Positive(parameters.GetOneFloat("rx", 1), name, "rx", loc);
                    Float ry = Positive(parameters.GetOneFloat("ry", 1), name, "ry", loc);
                    Float rz = Positive(parameters.GetOneFloat("rz", 1), name, "rz", loc);
                    return AffineSphere(renderFromObject, reverseOrientation, rx, ry, rz);
                }
                case "spheroid":
                {
                    Float radius = Positive(parameters.GetOneFloat("radius", 1), name, "radius", loc);
                    Float halfHeight = Positive(parameters.GetOneFloat("halfheight", 1.5f * radius), name, "halfheight", loc);
                    return AffineSphere(renderFromObject, reverseOrientation, radius, radius, halfHeight);
                }
                case "frustum":
                {
                    Float radius0 = parameters.GetOneFloat("radius0", 1);
                    Float radius1 = parameters.GetOneFloat("radius1", 0.5f);
                    Float halfHeight = Positive(parameters.GetOneFloat("halfheight", 1), name, "halfheight", loc);
                    if (radius0 < 0 || radius1 < 0 || radius0 + radius1 <= 0)
                    {
                        ErrorExit(loc, "frustum: \"radius0\" and \"radius1\" must not be negative and not both zero.");
                    }
                    SolidBuilder builder = new SolidBuilder(renderFromObject, reverseOrientation, alloc);
                    builder.AddFrustum(-halfHeight, halfHeight, radius0, radius1, true);
                    return builder.Finish("frustum");
                }
                case "tube":
                {
                    Float outer = Positive(parameters.GetOneFloat("outerradius", 1), name, "outerradius", loc);
                    Float inner = parameters.GetOneFloat("innerradius", 0.5f * outer);
                    Float halfHeight = Positive(parameters.GetOneFloat("halfheight", 1), name, "halfheight", loc);
                    if (!(inner > 0 && inner < outer))
                    {
                        ErrorExit(loc, "tube: \"innerradius\" must be between 0 and \"outerradius\".");
                    }
                    SolidBuilder builder = new SolidBuilder(renderFromObject, reverseOrientation, alloc);
                    builder.AddCylinder(outer, -halfHeight, halfHeight, 360, false);
                    builder.AddCylinder(inner, -halfHeight, halfHeight, 360, true);
                    builder.AddDisk(halfHeight, outer, inner, 360, false);
                    builder.AddDisk(-halfHeight, outer, inner, 360, true);
                    return builder.Finish("tube");
                }
                case "capsule":
                {
                    Float radius = Positive(parameters.GetOneFloat("radius", 0.5f), name, "radius", loc);
                    Float halfHeight = Positive(parameters.GetOneFloat("halfheight", 0.5f), name, "halfheight", loc);
                    SolidBuilder builder = new SolidBuilder(renderFromObject, reverseOrientation, alloc);
                    builder.AddCylinder(radius, -halfHeight, halfHeight, 360, false);
                    builder.AddSphereZone(radius, 0, radius, 360, halfHeight);
                    builder.AddSphereZone(radius, -radius, 0, 360, -halfHeight);
                    return builder.Finish("capsule");
                }
                case "ellipticcylinder":
                {
                    Float rx = Positive(parameters.GetOneFloat("rx", 1), name, "rx", loc);
                    Float ry = Positive(parameters.GetOneFloat("ry", 0.5f), name, "ry", loc);
                    Float halfHeight = Positive(parameters.GetOneFloat("halfheight", 1), name, "halfheight", loc);
                    SolidBuilder builder = new SolidBuilder(renderFromObject * Scale(rx, ry, 1), reverseOrientation, alloc);
                    builder.AddCylinder(1, -halfHeight, halfHeight, 360, false);
                    builder.AddDisk(halfHeight, 1, 0, 360, false);
                    builder.AddDisk(-halfHeight, 1, 0, 360, true);
                    return builder.Finish("ellipticcylinder");
                }
                case "wedge":
                {
                    string baseName = parameters.GetOneString("base", "cylinder");
                    Float radius = Positive(parameters.GetOneFloat("radius", 1), name, "radius", loc);
                    Float phiMax = parameters.GetOneFloat("phimax", 270);
                    if (!(phiMax > 0 && phiMax < 360))
                    {
                        ErrorExit(loc, "wedge: \"phimax\" must be between 0 and 360 degrees.");
                    }
                    SolidBuilder builder = new SolidBuilder(renderFromObject, reverseOrientation, alloc);
                    Float phi = Radians(phiMax);
                    if (baseName == "cylinder")
                    {
                        Float halfHeight = Positive(parameters.GetOneFloat("halfheight", 1), name, "halfheight", loc);
                        builder.AddCylinder(radius, -halfHeight, halfHeight, phiMax, false);
                        builder.AddDisk(halfHeight, radius, 0, phiMax, false);
                        builder.AddDisk(-halfHeight, radius, 0, phiMax, true);
                        builder.AddFace(new Point3f(0, 0, -halfHeight), new Vector3f(radius, 0, 0), new Vector3f(0, 0, 2 * halfHeight));
                        builder.AddFace(new Point3f(0, 0, -halfHeight), new Vector3f(0, 0, 2 * halfHeight),
                                        new Vector3f(radius * std.cos(phi), radius * std.sin(phi), 0));
                    }
                    else if (baseName == "sphere")
                    {
                        builder.AddSphereZone(radius, -radius, radius, phiMax, 0);
                        builder.AddHalfDisk(radius, 0, true);
                        builder.AddHalfDisk(radius, phiMax, false);
                    }
                    else
                    {
                        ErrorExit(loc, "wedge: \"base\" must be \"cylinder\" or \"sphere\".");
                    }
                    return builder.Finish("wedge");
                }
                case "lens":
                {
                    Float radius = Positive(parameters.GetOneFloat("radius", 1), name, "radius", loc);
                    Float halfThickness = Positive(parameters.GetOneFloat("halfthickness", 0.25f * radius), name, "halfthickness", loc);
                    // The sphere through the rim circle and the apex at the height halfThickness
                    Float sphereRadius = (radius * radius + halfThickness * halfThickness) / (2 * halfThickness);
                    SolidBuilder builder = new SolidBuilder(renderFromObject, reverseOrientation, alloc);
                    builder.AddSphereZone(sphereRadius, sphereRadius - halfThickness, sphereRadius, 360, halfThickness - sphereRadius);
                    builder.AddSphereZone(sphereRadius, -sphereRadius, halfThickness - sphereRadius, 360, sphereRadius - halfThickness);
                    return builder.Finish("lens");
                }
                case "roundcone":
                {
                    Float radius0 = Positive(parameters.GetOneFloat("radius0", 0.5f), name, "radius0", loc);
                    Float radius1 = Positive(parameters.GetOneFloat("radius1", 0.2f), name, "radius1", loc);
                    Float length = parameters.GetOneFloat("length", 1.5f);
                    if (!(length > std.abs(radius1 - radius0)))
                    {
                        ErrorExit(loc, "roundcone: \"length\" must exceed the difference of the radii (one sphere would contain the other).");
                    }
                    // The cone tangent to both spheres: its normals are (cos a rho, -sin a z) with sin a = (radius1 - radius0) / length
                    Float sinAlpha = (radius1 - radius0) / length;
                    Float cosAlpha = std.sqrt(1 - sinAlpha * sinAlpha);
                    SolidBuilder builder = new SolidBuilder(renderFromObject, reverseOrientation, alloc);
                    builder.AddSphereZone(radius0, -radius0, -radius0 * sinAlpha, 360, 0);
                    builder.AddSphereZone(radius1, -radius1 * sinAlpha, radius1, 360, length);
                    builder.AddFrustum(-radius0 * sinAlpha, length - radius1 * sinAlpha, radius0 * cosAlpha, radius1 * cosAlpha, false);
                    return builder.Finish("roundcone");
                }
                default:
                    ErrorExit(loc, "Unknown solid \"" + name + "\".");
                    return null;
            }
        }

        private static Float Positive(Float value, string shape, string parameter, FileLoc loc)
        {
            if (!(value > 0))
            {
                ErrorExit(loc, shape + ": \"" + parameter + "\" must be positive.");
            }
            return value;
        }

        // The unit sphere under the scale (a, b, c): an ellipsoid, sampled by solid angle through the affine map
        private static Shape AffineSphere(Transform renderFromObject, bool reverseOrientation, Float a, Float b, Float c)
        {
            Transform renderFromSphere = renderFromObject * Scale(a, b, c);
            return new Sphere(renderFromSphere, Inverse(renderFromSphere), reverseOrientation, 1, -1, 1, 360, true);
        }
    }

    // Builds the faces of a ClosedSolid in the object space of the solid
    internal sealed unsafe class SolidBuilder
    {
        private readonly Transform renderFromObject;
        private readonly Transform objectFromRender;
        private readonly bool reverseOrientation;
        private readonly Allocator alloc;
        private readonly List<SolidFace> faces = new List<SolidFace>();

        public SolidBuilder(Transform renderFromObject, bool reverseOrientation, Allocator alloc)
        {
            this.renderFromObject = renderFromObject;
            this.objectFromRender = Inverse(renderFromObject);
            this.reverseOrientation = reverseOrientation;
            this.alloc = alloc;
        }

        public Shape Finish(string description)
        {
            return new ClosedSolid(description, faces, reverseOrientation);
        }

        private void Add(Shape shape, bool planar, Point3f pointObject, Vector3f normalObject)
        {
            SolidFace face = new SolidFace();
            face.shape = shape;
            face.planar = planar;
            if (planar)
            {
                face.planePoint = renderFromObject.Apply(pointObject);
                Normal3f n = Normalize(renderFromObject.Apply(new Normal3f(normalObject.x, normalObject.y, normalObject.z)));
                face.planeNormal = new Vector3f(n.x, n.y, n.z);
            }
            faces.Add(face);
        }

        // The zone zMin <= z <= zMax, phi <= phiMax of the sphere of that radius whose center is at (0, 0, centerZ)
        public void AddSphereZone(Float radius, Float zMin, Float zMax, Float phiMaxDegrees, Float centerZ)
        {
            Transform renderFromSphere = renderFromObject * Translate(new Vector3f(0, 0, centerZ));
            Sphere sphere = new Sphere(renderFromSphere, Inverse(renderFromSphere), reverseOrientation, radius, zMin, zMax, phiMaxDegrees, true);
            Add(sphere, false, default, default);
        }

        // The cylinder about the z axis; inward turns its normals toward the axis (the wall of a hole)
        public void AddCylinder(Float radius, Float zMin, Float zMax, Float phiMaxDegrees, bool inward)
        {
            Cylinder cylinder = new Cylinder(renderFromObject, objectFromRender, reverseOrientation ^ inward, radius, zMin, zMax, phiMaxDegrees,
                                             "solidangle");
            Add(cylinder, false, default, default);
        }

        // The disk (or annulus, or sector) in the plane z = height; facesDown turns its normal to -z
        public void AddDisk(Float height, Float radius, Float innerRadius, Float phiMaxDegrees, bool facesDown)
        {
            Disk disk = new Disk(renderFromObject, objectFromRender, reverseOrientation ^ facesDown, height, radius, innerRadius, phiMaxDegrees);
            Add(disk, true, new Point3f(0, 0, height), new Vector3f(0, 0, facesDown ? -1 : 1));
        }

        // The half disk of the plane through the z axis at the azimuth phi (degrees), on the side of increasing radius, whose normal points to increasing phi
        // (outwardIsDecreasing turns it to decreasing phi)
        public void AddHalfDisk(Float radius, Float phiDegrees, bool outwardIsDecreasing)
        {
            // The local axes x, y, z of the disk go to z, the radial direction and z cross radial: a half disk (local y >= 0) of the radial side
            SquareMatrix4 permutation = new SquareMatrix4(0, 1, 0, 0,
                                                          0, 0, 1, 0,
                                                          1, 0, 0, 0,
                                                          0, 0, 0, 1);
            Transform renderFromDisk = renderFromObject * RotateZ(phiDegrees) * new Transform(permutation);
            Disk disk = new Disk(renderFromDisk, Inverse(renderFromDisk), reverseOrientation ^ outwardIsDecreasing, 0, radius, 0, 180);
            Float phi = Radians(phiDegrees);
            Float sign = outwardIsDecreasing ? -1 : 1;
            Add(disk, true, new Point3f(0, 0, 0), new Vector3f(-sign * std.sin(phi), sign * std.cos(phi), 0));
        }

        // The rectangle with the corner o and the edges a and b; the normal cross(a, b) points out of the solid
        public void AddFace(Point3f o, Vector3f a, Vector3f b)
        {
            List<int> counts = new List<int> { 4 };
            List<int> indices = new List<int> { 0, 1, 2, 3 };
            List<Point3f> points = new List<Point3f> { o, o + a, o + a + b, o + b };
            List<Normal3f> normals = new List<Normal3f>();
            List<Point2f> uvs = new List<Point2f> { new Point2f(0, 0), new Point2f(1, 0), new Point2f(1, 1), new Point2f(0, 1) };
            // The quadrics flip their normals in object space and the polygons in render space: a mirror turns the normals of a polygon the other way,
            // so the flip is given to the polygons here and every face of the solid is on the same side
            pstd.vector<Shape> made = Ngon.CreateShapes(renderFromObject, reverseOrientation != renderFromObject.SwapsHandedness(), counts, indices, points, normals, uvs, new List<int>(), false, alloc);
            Shape shape = made[0];
            Point3f[] renderCorners = new Point3f[4];
            for (int i = 0; i < 4; ++i)
            {
                renderCorners[i] = renderFromObject.Apply(points[i]);
            }
            if (made.size() == 1 && made[0] is Ngon && Rectangle.IsRectangle(renderCorners))
            {
                shape = new Rectangle(made[0] as Ngon, false);
            }
            Vector3f normal = Normalize(Cross(a, b));
            Add(shape, true, o, normal);
        }

        // The frustum from z0 (radius r0) to z1 (radius r1), z0 < z1, as a Cone with the caps (a cap of radius 0 is left out); equal radii are a Cylinder
        public void AddFrustum(Float z0, Float z1, Float r0, Float r1, bool caps)
        {
            Float length = z1 - z0;
            if (std.abs(r0 - r1) <= 1e-6f * (r0 + r1))
            {
                Cylinder cylinder = new Cylinder(renderFromObject, objectFromRender, reverseOrientation, r0, z0, z1, 360, "solidangle");
                Add(cylinder, false, default, default);
            }
            else if (r0 > r1)
            {
                // Base at z0 with the radius r0, apex above at height = length r0 / (r0 - r1)
                Float apex = length * r0 / (r0 - r1);
                Transform renderFromCone = renderFromObject * Translate(new Vector3f(0, 0, z0));
                Cone cone = new Cone(renderFromCone, Inverse(renderFromCone), reverseOrientation, apex, r0, 0, length, 360);
                Add(cone, false, default, default);
            }
            else
            {
                // Base at z1 with the radius r1, apex below at height = -length r1 / (r1 - r0)
                Float apex = -length * r1 / (r1 - r0);
                Transform renderFromCone = renderFromObject * Translate(new Vector3f(0, 0, z1));
                Cone cone = new Cone(renderFromCone, Inverse(renderFromCone), reverseOrientation, apex, r1, -length, 0, 360);
                Add(cone, false, default, default);
            }
            if (caps)
            {
                if (r1 > 0)
                {
                    AddDisk(z1, r1, 0, 360, false);
                }
                if (r0 > 0)
                {
                    AddDisk(z0, r0, 0, 360, true);
                }
            }
        }
    }
}  // namespace pbrt
