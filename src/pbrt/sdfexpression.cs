// (not in pbrt-v4) sdfexpression.cs
//
// A signed distance field of the scene language ("string sdf", see sdfshape.cs) for the things that are not a shape: the mean of the
// Gaussian process surfaces (gpisshape.cs, "mean" "sdf") and the distance of the macrofacet media ("sdfmacrofacet",
// macrofacetmedium.cs). The expression is parsed as the shape "sdf" parses it, with its meshes and grids loaded once.
//
//   "string sdf" "smoothunion(sphere(1), translate(box(.5,.5,.5), 1,0,0), .3)"
//   "point3 pmin" "point3 pmax"        the box of the field, where it does not know its own (SdfNode.Bounds)

using System;
using System.Collections.Generic;

namespace pbrt
{
    public static class SdfExpression
    {
        // The field and its box (the one given, else the field's own, else the default box of the shape "sdf")
        public static SdfNode Parse(ParameterDictionary parameters, FileLoc loc, string owner, out SdfVector lower, out SdfVector upper)
        {
            string expression = parameters.GetOneString("sdf", "");
            if (expression.Length == 0)
            {
                pbrt.ErrorExit(loc, owner + ": the \"string sdf\" expression is required.");
            }
            Point3f givenLower = parameters.GetOnePoint3f("pmin", new Point3f(-1.5f, -1.5f, -1.5f));
            Point3f givenUpper = parameters.GetOnePoint3f("pmax", new Point3f(1.5f, 1.5f, 1.5f));
            bool boxGiven = parameters.GetPoint3fArray("pmin").Count > 0 || parameters.GetPoint3fArray("pmax").Count > 0;
            lower = new SdfVector(givenLower.x, givenLower.y, givenLower.z);
            upper = new SdfVector(givenUpper.x, givenUpper.y, givenUpper.z);
            Dictionary<string, SdfNode> loaded = new Dictionary<string, SdfNode>();
            SdfParseContext context = new SdfParseContext();
            context.legacyPhases = parameters.GetOneBool("legacyphases", false);
            context.domainRadius = Math.Sqrt(Math.Max(lower.x * lower.x, upper.x * upper.x) + Math.Max(lower.y * lower.y, upper.y * upper.y) +
                                             Math.Max(lower.z * lower.z, upper.z * upper.z));
            context.meshLoader = (string file, int resolution, double padding, string sign) =>
            {
                string key = "mesh|" + file + "|" + resolution + "|" + padding + "|" + sign;
                if (!loaded.TryGetValue(key, out SdfNode node))
                {
                    node = SdfMeshLoader.Load(file, resolution, padding, sign);
                    loaded.Add(key, node);
                }
                return node;
            };
            context.vdbLoader = (string file, string grid) =>
            {
                string key = "vdb|" + file + "|" + grid;
                if (!loaded.TryGetValue(key, out SdfNode node))
                {
                    node = SdfVdbLoader.Load(file, grid);
                    loaded.Add(key, node);
                }
                return node;
            };
            SdfNode field = SdfParser.Parse(expression, context);
            if (!boxGiven && field.Bounds(out SdfVector fieldLower, out SdfVector fieldUpper, out bool grows))
            {
                double margin = 0.02 * Math.Max(fieldUpper.x - fieldLower.x, Math.Max(fieldUpper.y - fieldLower.y, fieldUpper.z - fieldLower.z)) + 1e-6;
                lower = new SdfVector(fieldLower.x - margin, fieldLower.y - margin, fieldLower.z - margin);
                upper = new SdfVector(fieldUpper.x + margin, fieldUpper.y + margin, fieldUpper.z + margin);
            }
            return field;
        }
    }
}
