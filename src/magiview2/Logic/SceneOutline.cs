// (not in pbrt-v4) magiview2/Logic/SceneOutline.cs
//
// What a scene file holds, as the Scene panel lists it: the camera, the lights, the shapes (each with the material in force where
// it is), and the materials. Read from the statements of the text, so it is the file as written: a shape's name is its kind and its
// number among the shapes of that kind.

using System;
using System.Collections.Generic;

namespace magiview2
{
    public enum OutlineKind
    {
        Camera,
        Light,
        Shape,
        Material
    }

    // OutlineItem Definition
    public sealed class OutlineItem
    {
        public OutlineKind Kind;
        public string Name;
        public string Detail;
        public SceneStatement Statement;
        // For a shape: the index (in the statements of the file) of the material statement in force, or -1
        public int MaterialIndex = -1;
        public int StatementIndex;
    }

    // SceneOutline Definition
    public sealed class SceneOutline
    {
        public readonly List<OutlineItem> Items = new List<OutlineItem>();
        public List<SceneStatement> Statements;

        public static SceneOutline Read(string text)
        {
            SceneOutline outline = new SceneOutline();
            outline.Statements = SceneText.Parse(text);
            Dictionary<string, int> counts = new Dictionary<string, int>();
            Dictionary<string, int> namedMaterials = new Dictionary<string, int>();
            List<int> materialStack = new List<int>();
            int currentMaterial = -1;
            for (int i = 0; i < outline.Statements.Count; ++i)
            {
                SceneStatement statement = outline.Statements[i];
                switch (statement.Directive)
                {
                case "AttributeBegin":
                case "TransformBegin":
                    materialStack.Add(currentMaterial);
                    break;
                case "AttributeEnd":
                case "TransformEnd":
                    if (materialStack.Count > 0)
                    {
                        currentMaterial = materialStack[materialStack.Count - 1];
                        materialStack.RemoveAt(materialStack.Count - 1);
                    }
                    break;
                case "Camera":
                    outline.Items.Add(Make(OutlineKind.Camera, "Camera", statement.Kind, statement, i, -1));
                    break;
                case "LightSource":
                case "AreaLightSource":
                {
                    string name = Count(counts, "light " + statement.Kind) > 1 ? statement.Kind + " " + counts["light " + statement.Kind] : statement.Kind;
                    string layer = statement.Find("layer") != null ? statement.Find("layer").Plain : "";
                    string detail = (statement.Directive == "AreaLightSource" ? "area" : "light") + (layer.Length > 0 ? " · " + layer : "");
                    outline.Items.Add(Make(OutlineKind.Light, name, detail, statement, i, -1));
                    break;
                }
                case "Material":
                {
                    currentMaterial = i;
                    string name = Count(counts, "material " + statement.Kind) > 1 ? statement.Kind + " " + counts["material " + statement.Kind] : statement.Kind;
                    outline.Items.Add(Make(OutlineKind.Material, name, "", statement, i, -1));
                    break;
                }
                case "MakeNamedMaterial":
                {
                    SceneParameter type = statement.Find("type");
                    string detail = type != null ? type.Plain : "";
                    outline.Items.Add(Make(OutlineKind.Material, statement.Kind, detail, statement, i, -1));
                    namedMaterials[statement.Kind] = i;
                    break;
                }
                case "NamedMaterial":
                    currentMaterial = namedMaterials.ContainsKey(statement.Kind) ? namedMaterials[statement.Kind] : -1;
                    break;
                case "Shape":
                {
                    string name = statement.Kind + " " + Count(counts, "shape " + statement.Kind);
                    outline.Items.Add(Make(OutlineKind.Shape, name, "", statement, i, currentMaterial));
                    break;
                }
                }
            }
            return outline;
        }

        private static OutlineItem Make(OutlineKind kind, string name, string detail, SceneStatement statement, int index, int material)
        {
            OutlineItem item = new OutlineItem();
            item.Kind = kind;
            item.Name = name;
            item.Detail = detail;
            item.Statement = statement;
            item.StatementIndex = index;
            item.MaterialIndex = material;
            return item;
        }

        private static int Count(Dictionary<string, int> counts, string key)
        {
            int value;
            counts.TryGetValue(key, out value);
            ++value;
            counts[key] = value;
            return value;
        }
    }
}
