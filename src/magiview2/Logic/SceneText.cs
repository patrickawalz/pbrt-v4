// (not in pbrt-v4) magiview2/Logic/SceneText.cs
//
// A scene file read as statements, enough to list what is in it and to change the parameters of one statement without touching
// the rest of the text: a statement is a directive (Camera, Integrator, Shape, ...), the quoted words and numbers that follow it,
// and its parameters, each of which is "type name" and a value (one value, or a list in brackets). The text is kept as it is; a
// change replaces the characters of one value, or adds a parameter after the last one of the statement.
//
//     List<SceneStatement> statements = SceneText.Parse(text);
//     text = SceneText.SetParameter(text, statements[3], "float", "roughness", "0.1");

using System;
using System.Collections.Generic;
using System.Text;

namespace magiview2
{
    // SceneParameter Definition
    public sealed class SceneParameter
    {
        public string Type;
        public string Name;
        // The value as it is written: a number, "text", true, or [ ... ] with its brackets
        public string Value;
        // The characters of the whole parameter, from its opening quote to the end of its value
        public int Start;
        public int End;
        // The characters of the value alone
        public int ValueStart;
        public int ValueEnd;

        // The value without brackets and quotes, for a parameter of one value
        public string Plain
        {
            get
            {
                string text = Value.Trim();
                if (text.StartsWith("[") && text.EndsWith("]"))
                {
                    text = text.Substring(1, text.Length - 2).Trim();
                }
                if (text.Length >= 2 && text.StartsWith("\"") && text.EndsWith("\""))
                {
                    text = text.Substring(1, text.Length - 2);
                }
                return text;
            }
        }

        public bool IsList
        {
            get { return Value.TrimStart().StartsWith("["); }
        }
    }

    // SceneStatement Definition
    public sealed class SceneStatement
    {
        public string Directive;
        // The first quoted word after the directive when it is not a parameter ("sphere" of Shape "sphere"), or empty
        public string Kind = "";
        // The characters of the whole statement (the directive up to the end of its last parameter or word)
        public int Start;
        public int End;
        // Where a parameter that is added goes: after the last parameter, or after the words that follow the directive
        public int InsertAt;
        public int Line;
        public List<SceneParameter> Parameters = new List<SceneParameter>();

        public SceneParameter Find(string name)
        {
            foreach (SceneParameter parameter in Parameters)
            {
                if (parameter.Name == name)
                {
                    return parameter;
                }
            }
            return null;
        }
    }

    // SceneText Definition
    public static class SceneText
    {
        private static readonly HashSet<string> ParameterTypes = new HashSet<string>
        {
            "integer", "float", "point2", "vector2", "point3", "vector3", "normal3", "normal", "point", "vector", "spectrum", "rgb",
            "blackbody", "bool", "string", "texture"
        };

        // The statements of the text, in order. Comments and what does not look like a statement are skipped.
        public static List<SceneStatement> Parse(string text)
        {
            List<SceneStatement> statements = new List<SceneStatement>();
            int i = 0;
            int line = 1;
            SceneStatement current = null;
            while (i < text.Length)
            {
                char c = text[i];
                if (c == '\n')
                {
                    ++line;
                    ++i;
                }
                else if (char.IsWhiteSpace(c))
                {
                    ++i;
                }
                else if (c == '#')
                {
                    while (i < text.Length && text[i] != '\n')
                    {
                        ++i;
                    }
                }
                else if (char.IsLetter(c))
                {
                    int start = i;
                    while (i < text.Length && (char.IsLetterOrDigit(text[i]) || text[i] == '_'))
                    {
                        ++i;
                    }
                    string word = text.Substring(start, i - start);
                    if (char.IsUpper(word[0]))
                    {
                        current = new SceneStatement();
                        current.Directive = word;
                        current.Start = start;
                        current.End = i;
                        current.InsertAt = i;
                        current.Line = line;
                        statements.Add(current);
                    }
                    else if (current != null)
                    {
                        // (a bare true or false that is not a value is not a statement: nothing to do)
                        current.End = i;
                    }
                }
                else if (c == '"')
                {
                    int start = i;
                    ++i;
                    while (i < text.Length && text[i] != '"')
                    {
                        if (text[i] == '\n')
                        {
                            ++line;
                        }
                        ++i;
                    }
                    int quoteEnd = Math.Min(text.Length, i + 1);
                    string inside = start + 1 <= text.Length && i <= text.Length ? text.Substring(start + 1, Math.Max(0, i - start - 1)) : "";
                    i = quoteEnd;
                    if (current == null)
                    {
                        continue;
                    }
                    string[] words = inside.Split(new char[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                    if (words.Length == 2 && ParameterTypes.Contains(words[0].Replace("[]", "")))
                    {
                        SceneParameter parameter = new SceneParameter();
                        parameter.Type = words[0];
                        parameter.Name = words[1];
                        parameter.Start = start;
                        // the value
                        int j = i;
                        while (j < text.Length && char.IsWhiteSpace(text[j]))
                        {
                            if (text[j] == '\n')
                            {
                                ++line;
                            }
                            ++j;
                        }
                        parameter.ValueStart = j;
                        if (j < text.Length && text[j] == '[')
                        {
                            int depth = 0;
                            bool quoted = false;
                            while (j < text.Length)
                            {
                                char d = text[j];
                                if (d == '"')
                                {
                                    quoted = !quoted;
                                }
                                else if (!quoted && d == '[')
                                {
                                    ++depth;
                                }
                                else if (!quoted && d == ']')
                                {
                                    --depth;
                                    if (depth == 0)
                                    {
                                        ++j;
                                        break;
                                    }
                                }
                                else if (d == '\n')
                                {
                                    ++line;
                                }
                                ++j;
                            }
                        }
                        else if (j < text.Length && text[j] == '"')
                        {
                            ++j;
                            while (j < text.Length && text[j] != '"')
                            {
                                ++j;
                            }
                            j = Math.Min(text.Length, j + 1);
                        }
                        else
                        {
                            while (j < text.Length && !char.IsWhiteSpace(text[j]))
                            {
                                ++j;
                            }
                        }
                        parameter.ValueEnd = j;
                        parameter.End = j;
                        parameter.Value = text.Substring(parameter.ValueStart, parameter.ValueEnd - parameter.ValueStart);
                        current.Parameters.Add(parameter);
                        current.End = j;
                        current.InsertAt = j;
                        i = j;
                    }
                    else
                    {
                        if (current.Kind.Length == 0 && current.Parameters.Count == 0)
                        {
                            current.Kind = inside;
                        }
                        current.End = i;
                        if (current.Parameters.Count == 0)
                        {
                            current.InsertAt = i;
                        }
                    }
                }
                else if (c == '[')
                {
                    // (the numbers of a directive such as Transform or LookAt)
                    int end = text.IndexOf(']', i);
                    i = end < 0 ? text.Length : end + 1;
                    if (current != null && current.Parameters.Count == 0)
                    {
                        current.End = i;
                        current.InsertAt = i;
                    }
                }
                else
                {
                    // (a number)
                    int start = i;
                    while (i < text.Length && !char.IsWhiteSpace(text[i]))
                    {
                        ++i;
                    }
                    if (current != null && current.Parameters.Count == 0)
                    {
                        current.End = i;
                        current.InsertAt = i;
                    }
                    if (i == start)
                    {
                        ++i;
                    }
                }
            }
            return statements;
        }

        // The text with the parameter of the statement set: its value replaced, or the parameter added
        public static string SetParameter(string text, SceneStatement statement, string type, string name, string value)
        {
            SceneParameter existing = statement.Find(name);
            if (existing != null)
            {
                if (existing.Type != type && existing.Type.Replace("[]", "") != type)
                {
                    // (the type is changed too)
                    return text.Substring(0, existing.Start) + "\"" + type + " " + name + "\" " + value + text.Substring(existing.End);
                }
                return text.Substring(0, existing.ValueStart) + value + text.Substring(existing.ValueEnd);
            }
            string added = " \"" + type + " " + name + "\" " + value;
            return text.Substring(0, statement.InsertAt) + added + text.Substring(statement.InsertAt);
        }

        // The text without the parameter (nothing changes where the statement has none of that name)
        public static string RemoveParameter(string text, SceneStatement statement, string name)
        {
            SceneParameter existing = statement.Find(name);
            if (existing == null)
            {
                return text;
            }
            int start = existing.Start;
            // (the white space before it goes with it)
            while (start > 0 && (text[start - 1] == ' ' || text[start - 1] == '\t'))
            {
                --start;
            }
            return text.Substring(0, start) + text.Substring(existing.End);
        }

        public static SceneStatement FirstOf(List<SceneStatement> statements, string directive)
        {
            foreach (SceneStatement statement in statements)
            {
                if (statement.Directive == directive)
                {
                    return statement;
                }
            }
            return null;
        }
    }
}
