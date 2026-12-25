// (not in pbrt-v4) Luminaires in ANSI/IES TM-33 (ATLA S001) files, XML or JSON, as a profile of the candela of the luminaire.
//
// The format has many dialects (TM-33-18 `IESTM33`, the ATLA S001 draft `ATLA_S001_A`, `LuminaireOpticalData`, JSON versions of them). What is read:
//   Emitter (one or more)        Quantity, RatedLumens, InputWattage, ColorTemperature/FixedCCT (kept as the keyword ATLA_CCT)
//   intensity table              LuminousIntensity (IntData h= v=, or the JSON arrays h, v, IntDataSymm / IntData) or IntensityDistribution
//                                (IntensityData horz= vert=, optionally with HorizontalAngles / VerticalAngles lists), Multiplier, Units,
//                                AbsolutePhotometry, PhotometryType or the type of the Gonioradiometer (A, B, C)
//   LuminousFlux                 the flux of the emitter, for a table that is relative
// The symmetry is taken from the planes that the table has (what Symm_* says is a statement about the same planes). The table must be complete:
// a missing value is an error. Photon, radiant and spectral intensities are not luminous and are not read.
//
// More than one emitter (or a quantity above one): the luminaire is the sum of their intensities in the far field, as a table on the union of
// their angles (exact at the angles of every emitter). The places of the emitters, their emission areas and their spectra are not used.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;

namespace pbrt
{
    public sealed partial class IesProfile
    {
        // One element of the file: XML elements and JSON members are read into the same tree
        private sealed class AtlaNode
        {
            public string name;
            public string text = "";
            public Dictionary<string, string> attributes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            public List<AtlaNode> children = new List<AtlaNode>();
            // a JSON array of numbers
            public double[] numbers;

            public AtlaNode Child(string childName)
            {
                foreach (AtlaNode child in children)
                {
                    if (string.Equals(child.name, childName, StringComparison.OrdinalIgnoreCase))
                        return child;
                }
                return null;
            }

            public List<AtlaNode> ChildrenNamed(string childName)
            {
                List<AtlaNode> list = new List<AtlaNode>();
                foreach (AtlaNode child in children)
                {
                    if (string.Equals(child.name, childName, StringComparison.OrdinalIgnoreCase))
                        list.Add(child);
                }
                return list;
            }

            public AtlaNode Descendant(string descendantName)
            {
                foreach (AtlaNode child in children)
                {
                    if (string.Equals(child.name, descendantName, StringComparison.OrdinalIgnoreCase))
                        return child;
                }
                foreach (AtlaNode child in children)
                {
                    AtlaNode found = child.Descendant(descendantName);
                    if (found != null)
                        return found;
                }
                return null;
            }

            public void CollectDescendants(string descendantName, List<AtlaNode> list, string stopAt)
            {
                foreach (AtlaNode child in children)
                {
                    if (string.Equals(child.name, descendantName, StringComparison.OrdinalIgnoreCase))
                    {
                        list.Add(child);
                        continue;
                    }
                    if (stopAt != null && string.Equals(child.name, stopAt, StringComparison.OrdinalIgnoreCase))
                        continue;
                    child.CollectDescendants(descendantName, list, stopAt);
                }
            }
        }

        // The ATLA S001 / TM-33 files are XML or JSON: IES and EULUMDAT files never start with '<' or '{'
        private static bool LooksLikeAtla(string text)
        {
            int i = 0;
            if (text.Length > 0 && text[0] == '\uFEFF')
                i = 1;
            while (i < text.Length && char.IsWhiteSpace(text[i]))
                ++i;
            return i < text.Length && (text[i] == '<' || text[i] == '{');
        }

        private static readonly HashSet<string> AtlaNumberArrays = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "h", "v", "horz", "vert", "horizontal", "vertical", "IntData", "IntDataSymm", "IntensityData", "HorizontalAngles", "VerticalAngles"
        };

        private AtlaNode ReadAtlaTree(string text)
        {
            int first = text.Length > 0 && text[0] == '\uFEFF' ? 1 : 0;
            while (first < text.Length && char.IsWhiteSpace(text[first]))
                ++first;
            if (text[first] == '{')
            {
                JsonDocument document;
                try
                {
                    JsonDocumentOptions options = new JsonDocumentOptions();
                    options.AllowTrailingCommas = true;
                    options.CommentHandling = JsonCommentHandling.Skip;
                    document = JsonDocument.Parse(text, options);
                }
                catch (JsonException e)
                {
                    Fail("the JSON of the ATLA file cannot be read (" + e.Message + ")");
                    return null;
                }
                AtlaNode root = new AtlaNode();
                root.name = "root";
                FromJson(root, document.RootElement);
                return root;
            }
            // XML 1.1 declarations (the ATLA S001 draft has one) are not read by .NET: the declaration says nothing that is used here
            string body = Regex.Replace(text.Substring(first), @"^<\?xml[^>]*\?>", "");
            XmlReaderSettings settings = new XmlReaderSettings();
            settings.DtdProcessing = DtdProcessing.Prohibit;
            settings.XmlResolver = null;
            settings.IgnoreComments = true;
            settings.IgnoreProcessingInstructions = true;
            AtlaNode top = null;
            Stack<AtlaNode> stack = new Stack<AtlaNode>();
            try
            {
                using (XmlReader reader = XmlReader.Create(new StringReader(body), settings))
                {
                    while (reader.Read())
                    {
                        if (reader.NodeType == XmlNodeType.Element)
                        {
                            AtlaNode node = new AtlaNode();
                            node.name = reader.LocalName;
                            bool empty = reader.IsEmptyElement;
                            if (reader.HasAttributes)
                            {
                                while (reader.MoveToNextAttribute())
                                    node.attributes[reader.LocalName] = reader.Value;
                                reader.MoveToElement();
                            }
                            if (stack.Count > 0)
                                stack.Peek().children.Add(node);
                            else
                                top = node;
                            if (!empty)
                                stack.Push(node);
                        }
                        else if (reader.NodeType == XmlNodeType.Text || reader.NodeType == XmlNodeType.CDATA)
                        {
                            if (stack.Count > 0)
                                stack.Peek().text += reader.Value;
                        }
                        else if (reader.NodeType == XmlNodeType.EndElement)
                        {
                            stack.Pop();
                        }
                    }
                }
            }
            catch (XmlException e)
            {
                Fail("the XML of the ATLA file cannot be read (" + e.Message + ")");
            }
            if (top == null)
                Fail("the ATLA file has no content");
            return top;
        }

        private void FromJson(AtlaNode parent, JsonElement element)
        {
            if (element.ValueKind != JsonValueKind.Object)
                return;
            foreach (JsonProperty property in element.EnumerateObject())
                AddJsonMember(parent, property.Name, property.Value);
        }

        private void AddJsonMember(AtlaNode parent, string name, JsonElement value)
        {
            switch (value.ValueKind)
            {
                case JsonValueKind.Object:
                {
                    AtlaNode node = new AtlaNode();
                    node.name = name;
                    parent.children.Add(node);
                    FromJson(node, value);
                    break;
                }
                case JsonValueKind.Array:
                {
                    bool allNumbers = true;
                    foreach (JsonElement item in value.EnumerateArray())
                    {
                        if (item.ValueKind != JsonValueKind.Number)
                            allNumbers = false;
                    }
                    if (allNumbers && AtlaNumberArrays.Contains(name))
                    {
                        AtlaNode node = new AtlaNode();
                        node.name = name;
                        List<double> list = new List<double>();
                        foreach (JsonElement item in value.EnumerateArray())
                            list.Add(item.GetDouble());
                        node.numbers = list.ToArray();
                        parent.children.Add(node);
                    }
                    else
                    {
                        foreach (JsonElement item in value.EnumerateArray())
                            AddJsonMember(parent, name, item);
                    }
                    break;
                }
                case JsonValueKind.String:
                case JsonValueKind.Number:
                case JsonValueKind.True:
                case JsonValueKind.False:
                {
                    AtlaNode node = new AtlaNode();
                    node.name = name;
                    node.text = value.ValueKind == JsonValueKind.String ? value.GetString() :
                                value.ValueKind == JsonValueKind.True ? "true" :
                                value.ValueKind == JsonValueKind.False ? "false" : value.GetRawText();
                    parent.children.Add(node);
                    break;
                }
                default:
                    break;
            }
        }

        private static bool AtlaNumber(string text, out double value)
        {
            return double.TryParse(text.Trim().Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out value) &&
                   !double.IsNaN(value) && !double.IsInfinity(value);
        }

        // A number of an element that may be missing, or hold a word (the Regulatory element says Measured, Nominal or Rated): 0 for those
        private static double AtlaOptional(AtlaNode node)
        {
            if (node == null || !AtlaNumber(node.text, out double value) || value < 0)
                return 0;
            return value;
        }

        private double AtlaValue(AtlaNode node, string childName, double fallback)
        {
            AtlaNode child = node.Descendant(childName);
            if (child == null)
                return fallback;
            if (!AtlaNumber(child.text, out double value))
                Fail("the ATLA element " + childName + " is not a number (\"" + child.text.Trim() + "\")");
            return value;
        }

        private static double[] AtlaList(AtlaNode node)
        {
            if (node.numbers != null)
                return node.numbers;
            List<double> list = new List<double>();
            foreach (string piece in node.text.Split(new char[] { ' ', '\t', '\r', '\n', ';', ',' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (AtlaNumber(piece, out double value))
                    list.Add(value);
            }
            return list.ToArray();
        }

        private static double[] AtlaUnique(List<double> angles)
        {
            List<double> sorted = new List<double>(angles);
            sorted.Sort();
            List<double> unique = new List<double>();
            foreach (double angle in sorted)
            {
                if (unique.Count == 0 || angle - unique[unique.Count - 1] > 1e-6)
                    unique.Add(angle);
            }
            return unique.ToArray();
        }

        private static int AtlaIndex(double[] angles, double angle)
        {
            int index = Array.BinarySearch(angles, angle);
            if (index >= 0)
                return index;
            index = ~index;
            if (index < angles.Length && Math.Abs(angles[index] - angle) <= 1e-6)
                return index;
            if (index > 0 && Math.Abs(angles[index - 1] - angle) <= 1e-6)
                return index - 1;
            return -1;
        }

        // The profile of one emitter (one quantity of it), and its luminaire flux
        private sealed class AtlaEmitter
        {
            public IesProfile profile;
            public int quantity;
            public double inputWatts;
            public double ratedLumens;
        }

        private void ParseAtla(string text)
        {
            AtlaNode root = ReadAtlaTree(text);
            List<AtlaNode> emitterNodes = new List<AtlaNode>();
            root.CollectDescendants("Emitter", emitterNodes, "Emitter");
            if (emitterNodes.Count == 0)
                Fail("the ATLA file has no Emitter");

            string gonioType = null;
            AtlaNode gonio = root.Descendant("Gonioradiometer");
            if (gonio != null && gonio.Child("Type") != null)
                gonioType = gonio.Child("Type").text.Trim();

            List<AtlaEmitter> emitters = new List<AtlaEmitter>();
            for (int i = 0; i < emitterNodes.Count; ++i)
                emitters.Add(BuildAtlaEmitter(emitterNodes[i], gonioType, i));

            IesProfile first = emitters[0].profile;
            double watts = 0;
            double lumens = 0;
            foreach (AtlaEmitter emitter in emitters)
            {
                watts += emitter.quantity * emitter.inputWatts;
                lumens += emitter.quantity * emitter.ratedLumens;
            }

            if (emitters.Count == 1 && emitters[0].quantity == 1)
            {
                CopyFrom(first);
            }
            else
            {
                CombineAtlaEmitters(emitters);
            }
            sourceName = first.sourceName.Length > 0 ? first.sourceName : sourceName;
            inputWatts = watts;
            version = "TM-33";
            AtlaNode cct = root.Descendant("FixedCCT");
            if (cct != null)
                keywords["ATLA_CCT"] = cct.text.Trim();
            AtlaNode header = root.Child("Header");
            if (header != null)
            {
                foreach (string key in new string[] { "Manufacturer", "CatalogNumber", "Description", "Laboratory", "ReportNumber" })
                {
                    AtlaNode child = header.Child(key);
                    if (child != null && child.text.Trim().Length > 0)
                        keywords[key.ToUpperInvariant()] = child.text.Trim();
                }
            }
            keywords["ATLA_EMITTERS"] = emitters.Count.ToString(CultureInfo.InvariantCulture);
            if (lumens > 0)
                keywords["ATLA_RATEDLUMENS"] = lumens.ToString("R", CultureInfo.InvariantCulture);
        }

        private void CopyFrom(IesProfile other)
        {
            lampCount = other.lampCount;
            lumensPerLamp = other.lumensPerLamp;
            candelaMultiplier = other.candelaMultiplier;
            photometricType = other.photometricType;
            unitsType = other.unitsType;
            width = other.width;
            length = other.length;
            height = other.height;
            ballastFactor = other.ballastFactor;
            ballastLampPhotometricFactor = other.ballastLampPhotometricFactor;
            inputWatts = other.inputWatts;
            verticalAngles = other.verticalAngles;
            horizontalAngles = other.horizontalAngles;
            values = other.values;
            Finish();
        }

        private static string AtlaWhat(int index)
        {
            return "Emitter " + (index + 1);
        }

        private static bool AtlaBool(AtlaNode node, string childName, out bool value)
        {
            value = false;
            AtlaNode child = node.Descendant(childName);
            if (child == null)
                return false;
            string text = child.text.Trim().ToLowerInvariant();
            if (text == "true" || text == "1" || text == "yes")
                value = true;
            else if (text != "false" && text != "0" && text != "no")
                return false;
            return true;
        }

        private AtlaEmitter BuildAtlaEmitter(AtlaNode node, string gonioType, int index)
        {
            string what = AtlaWhat(index);
            AtlaEmitter emitter = new AtlaEmitter();
            // (a quantity of -1, or 4294967295 as an unsigned number, is how some writers say that the number of emitters is not given)
            AtlaNode quantityNode = node.Child("Quantity");
            double quantity = 1;
            if (quantityNode != null && quantityNode.text.Trim().Length > 0)
            {
                if (!AtlaNumber(quantityNode.text, out quantity))
                    Fail(what + " has a quantity that is not a number (\"" + quantityNode.text.Trim() + "\")");
                if (quantity == -1 || quantity == 4294967295.0)
                    quantity = 1;
            }
            if (quantity < 1 || quantity != Math.Floor(quantity) || quantity > 1e6)
                Fail(what + " has the quantity " + quantity);
            emitter.quantity = (int)quantity;
            emitter.ratedLumens = AtlaOptional(node.Child("RatedLumens"));
            emitter.inputWatts = AtlaOptional(node.Child("InputWattage"));
            // the flux of the luminous data (the Regulatory element has an element of that name that says Measured, Nominal or Rated)
            AtlaNode luminousData = node.Child("LuminousData");
            double luminousFlux = luminousData != null ? AtlaOptional(luminousData.Child("LuminousFlux")) : 0;
            if (luminousFlux == 0)
                luminousFlux = AtlaOptional(node.Child("LuminousFlux"));

            AtlaNode intensity = node.Descendant("LuminousIntensity");
            if (intensity == null)
                intensity = node.Descendant("IntensityDistribution");
            // the table can be directly in the LuminousData (TM-33-23 drafts)
            if (intensity == null && luminousData != null && (luminousData.Child("IntData") != null || luminousData.Child("IntensityData") != null))
                intensity = luminousData;
            if (intensity == null)
            {
                if (node.Descendant("PhotonIntensity") != null || node.Descendant("RadiantIntensity") != null)
                    Fail(what + " has photon or radiant intensities and no luminous intensity");
                Fail(what + " has no luminous intensity table");
            }
            AtlaNode metric = intensity.Child("Metric");
            if (metric != null && metric.text.Trim().Length > 0 && !metric.text.Trim().Equals("Luminous", StringComparison.OrdinalIgnoreCase))
                Fail(what + " has intensities of the metric " + metric.text.Trim() + ", and not luminous ones");

            // the table
            List<double> hList = new List<double>();
            List<double> vList = new List<double>();
            List<double> cellValues = new List<double>();
            bool cellsHaveAngles = false;
            List<double> flat = new List<double>();
            foreach (AtlaNode child in intensity.children)
            {
                bool isData = string.Equals(child.name, "IntData", StringComparison.OrdinalIgnoreCase) ||
                              string.Equals(child.name, "IntensityData", StringComparison.OrdinalIgnoreCase) ||
                              string.Equals(child.name, "IntDataSymm", StringComparison.OrdinalIgnoreCase);
                if (!isData)
                    continue;
                if (child.numbers != null)
                {
                    flat.AddRange(child.numbers);
                    continue;
                }
                string hText = null;
                string vText = null;
                foreach (string key in new string[] { "h", "horz", "horizontal" })
                {
                    if (child.attributes.ContainsKey(key))
                        hText = child.attributes[key];
                }
                foreach (string key in new string[] { "v", "vert", "vertical" })
                {
                    if (child.attributes.ContainsKey(key))
                        vText = child.attributes[key];
                }
                if (hText != null && vText != null)
                {
                    double h = 0;
                    double v = 0;
                    double value = 0;
                    if (!AtlaNumber(hText, out h) || !AtlaNumber(vText, out v) || !AtlaNumber(child.text, out value))
                        Fail(what + " has a value of the table that is not a number (h=" + hText + " v=" + vText + " \"" + child.text.Trim() + "\")");
                    hList.Add(h);
                    vList.Add(v);
                    cellValues.Add(value);
                    cellsHaveAngles = true;
                }
                else
                {
                    flat.AddRange(AtlaList(child));
                }
            }

            double[] horizontal;
            double[] vertical;
            double[][] table;
            if (cellsHaveAngles && flat.Count == 0)
            {
                horizontal = AtlaUnique(hList);
                vertical = AtlaUnique(vList);
                table = new double[horizontal.Length][];
                for (int k = 0; k < table.Length; ++k)
                {
                    table[k] = new double[vertical.Length];
                    for (int g = 0; g < vertical.Length; ++g)
                        table[k][g] = double.NaN;
                }
                for (int c = 0; c < cellValues.Count; ++c)
                {
                    int k = AtlaIndex(horizontal, hList[c]);
                    int g = AtlaIndex(vertical, vList[c]);
                    if (!double.IsNaN(table[k][g]))
                        Fail(what + " has the angles h=" + hList[c] + " v=" + vList[c] + " twice in its table");
                    table[k][g] = cellValues[c];
                }
                for (int k = 0; k < table.Length; ++k)
                {
                    for (int g = 0; g < vertical.Length; ++g)
                    {
                        if (double.IsNaN(table[k][g]))
                            Fail(what + " has no value at h=" + horizontal[k] + " v=" + vertical[g] + " (its table is not complete)");
                    }
                }
            }
            else
            {
                // the angles as lists, the values in order: the horizontal angle the slower index
                AtlaNode hNode = null;
                AtlaNode vNode = null;
                foreach (string key in new string[] { "h", "horz", "horizontal", "HorizontalAngles" })
                {
                    if (hNode == null)
                        hNode = intensity.Child(key);
                }
                foreach (string key in new string[] { "v", "vert", "vertical", "VerticalAngles" })
                {
                    if (vNode == null)
                        vNode = intensity.Child(key);
                }
                if (hNode == null || vNode == null)
                    Fail(what + " has intensities without their angles");
                double[] hAngles = AtlaList(hNode);
                double[] vAngles = AtlaList(vNode);
                if (hAngles.Length == 0 || vAngles.Length == 0)
                    Fail(what + " has empty lists of angles");
                if (flat.Count != hAngles.Length * vAngles.Length)
                    Fail(what + " has " + flat.Count + " intensities for " + hAngles.Length + " horizontal and " + vAngles.Length + " vertical angles");
                horizontal = AtlaUnique(new List<double>(hAngles));
                vertical = AtlaUnique(new List<double>(vAngles));
                if (horizontal.Length != hAngles.Length || vertical.Length != vAngles.Length)
                    Fail(what + " has an angle twice in its lists");
                table = new double[horizontal.Length][];
                for (int k = 0; k < hAngles.Length; ++k)
                {
                    int row = AtlaIndex(horizontal, hAngles[k]);
                    table[row] = new double[vertical.Length];
                    for (int g = 0; g < vAngles.Length; ++g)
                        table[row][AtlaIndex(vertical, vAngles[g])] = flat[k * vAngles.Length + g];
                }
            }
            for (int k = 0; k < table.Length; ++k)
            {
                for (int g = 0; g < table[k].Length; ++g)
                {
                    if (double.IsNaN(table[k][g]) || double.IsInfinity(table[k][g]) || table[k][g] < 0)
                        Fail(what + " has an intensity that is negative or not a number (h=" + horizontal[k] + " v=" + vertical[g] + ")");
                }
            }

            // the system of angles
            IesPhotometricType type = IesPhotometricType.TypeC;
            string typeText = null;
            AtlaNode typeNode = intensity.Child("PhotometryType");
            if (typeNode != null && typeNode.text.Trim().Length > 0)
                typeText = typeNode.text.Trim();
            else if (gonioType != null)
                typeText = gonioType;
            if (typeText != null)
            {
                string letters = Regex.Replace(typeText.ToUpperInvariant(), "[^A-Z]", "");
                if (letters.EndsWith("TYPEA") || letters == "A" || letters.EndsWith("CIEA") || letters.EndsWith("IESA"))
                    type = IesPhotometricType.TypeA;
                else if (letters.EndsWith("TYPEB") || letters == "B" || letters.EndsWith("CIEB") || letters.EndsWith("IESB"))
                    type = IesPhotometricType.TypeB;
            }
            if (type == IesPhotometricType.TypeC)
            {
                if (vertical[0] < -1e-6 || vertical[vertical.Length - 1] > 180 + 1e-6)
                    Fail(what + " has vertical angles outside 0 to 180 degrees");
                if (horizontal[0] < -1e-6 || horizontal[horizontal.Length - 1] > 360 + 1e-6)
                    Fail(what + " has horizontal angles outside 0 to 360 degrees");
            }
            else
            {
                if (vertical[0] < -90 - 1e-6 || vertical[vertical.Length - 1] > 90 + 1e-6 ||
                    horizontal[0] < -90 - 1e-6 || horizontal[horizontal.Length - 1] > 90 + 1e-6)
                    Fail(what + " has angles outside -90 to 90 degrees");
            }

            // the scale of the values
            double multiplier = AtlaValue(intensity, "Multiplier", 1);
            if (!(multiplier > 0))
                Fail(what + " has the multiplier " + multiplier);
            AtlaNode unitsNode = intensity.Child("Units");
            string units = unitsNode != null ? unitsNode.text.Trim().ToLowerInvariant() : "";
            bool perKilolumen = units.Contains("kilolumen") || units.Contains("klm") || units == "relative";
            bool absolute = true;
            if (AtlaBool(intensity, "AbsolutePhotometry", out bool absoluteValue))
                absolute = absoluteValue;
            double targetFlux = luminousFlux > 0 ? luminousFlux : emitter.ratedLumens;
            if (perKilolumen && targetFlux > 0)
                multiplier *= targetFlux / 1000;

            IesProfile profile = new IesProfile();
            profile.sourceName = sourceName;
            profile.lampCount = 1;
            profile.lumensPerLamp = -1;
            profile.candelaMultiplier = multiplier;
            profile.photometricType = type;
            profile.unitsType = 2;
            profile.ballastFactor = 1;
            profile.ballastLampPhotometricFactor = 1;
            profile.horizontalAngles = horizontal;
            profile.verticalAngles = vertical;
            profile.values = table;
            profile.Finish();
            // a table that is relative (no absolute photometry, and not per kilolumen) is a distribution of the flux of the emitter
            if (!perKilolumen && !absolute && targetFlux > 0 && profile.Flux > 0)
            {
                profile.candelaMultiplier = multiplier * targetFlux / profile.Flux;
                profile.Finish();
            }
            emitter.profile = profile;
            return emitter;
        }

        private static bool SameAngles(double[] a, double[] b)
        {
            if (a.Length != b.Length)
                return false;
            for (int i = 0; i < a.Length; ++i)
            {
                if (Math.Abs(a[i] - b[i]) > 1e-6)
                    return false;
            }
            return true;
        }

        private void CombineAtlaEmitters(List<AtlaEmitter> emitters)
        {
            IesProfile first = emitters[0].profile;
            bool sameGrid = true;
            bool allTypeC = true;
            foreach (AtlaEmitter emitter in emitters)
            {
                IesProfile other = emitter.profile;
                if (other.photometricType != first.photometricType || !SameAngles(other.horizontalAngles, first.horizontalAngles) ||
                    !SameAngles(other.verticalAngles, first.verticalAngles))
                    sameGrid = false;
                if (other.photometricType != IesPhotometricType.TypeC)
                    allTypeC = false;
            }
            if (!sameGrid && !allTypeC)
                Fail("the emitters have different tables of angles and are not of type C, so they cannot be added");

            double[] horizontal;
            double[] vertical;
            double[][] table;
            if (sameGrid)
            {
                horizontal = first.horizontalAngles;
                vertical = first.verticalAngles;
                table = new double[horizontal.Length][];
                for (int k = 0; k < horizontal.Length; ++k)
                {
                    table[k] = new double[vertical.Length];
                    foreach (AtlaEmitter emitter in emitters)
                    {
                        for (int g = 0; g < vertical.Length; ++g)
                            table[k][g] += emitter.quantity * emitter.profile.values[k][g] * emitter.profile.ValueScale;
                    }
                }
            }
            else
            {
                // the union of the angles, with the images of the planes by the symmetries that the tables can have
                List<double> verticalList = new List<double>();
                List<double> horizontalList = new List<double>();
                horizontalList.Add(0);
                foreach (AtlaEmitter emitter in emitters)
                {
                    verticalList.AddRange(emitter.profile.verticalAngles);
                    foreach (double a in emitter.profile.horizontalAngles)
                    {
                        foreach (double image in new double[] { a, 360 - a, 180 - a, 180 + a })
                        {
                            double wrapped = image % 360;
                            if (wrapped < 0)
                                wrapped += 360;
                            if (wrapped > 360 - 1e-6)
                                wrapped = 0;
                            horizontalList.Add(wrapped);
                        }
                    }
                }
                vertical = AtlaUnique(verticalList);
                double[] around = AtlaUnique(horizontalList);
                horizontal = new double[around.Length + 1];
                Array.Copy(around, horizontal, around.Length);
                horizontal[around.Length] = 360;
                table = new double[horizontal.Length][];
                for (int k = 0; k < horizontal.Length; ++k)
                {
                    table[k] = new double[vertical.Length];
                    double phi = horizontal[k] * Math.PI / 180;
                    for (int g = 0; g < vertical.Length; ++g)
                    {
                        double theta = vertical[g] * Math.PI / 180;
                        double sinTheta = Math.Sin(theta);
                        foreach (AtlaEmitter emitter in emitters)
                            table[k][g] += emitter.quantity * emitter.profile.Candela(sinTheta * Math.Cos(phi), sinTheta * Math.Sin(phi), Math.Cos(theta));
                    }
                }
            }
            lampCount = 1;
            lumensPerLamp = -1;
            candelaMultiplier = 1;
            photometricType = first.photometricType;
            unitsType = 2;
            ballastFactor = 1;
            ballastLampPhotometricFactor = 1;
            horizontalAngles = horizontal;
            verticalAngles = vertical;
            values = table;
            Finish();
        }
    }
}
