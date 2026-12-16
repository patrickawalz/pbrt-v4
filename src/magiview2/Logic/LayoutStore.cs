// (not in pbrt-v4) magiview2/Logic/LayoutStore.cs
//
// Which panes are open and how large they are, for every page, kept between runs in a small text file (one line for each pane: its key,
// 1 or 0 for open, and its size in device independent pixels). A pane that has no line is open at the size its page gives it.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace magiview2
{
    // PaneState Definition
    public sealed class PaneState
    {
        public bool Open;
        public double Size;
    }

    // LayoutStore Definition
    public static class LayoutStore
    {
        private static readonly Dictionary<string, PaneState> states = new Dictionary<string, PaneState>();
        private static string filePath;
        private static bool loaded;

        // The file of the layout (the settings folder of the user, unless a test sets another)
        public static string FilePath
        {
            get
            {
                if (filePath == null)
                {
                    filePath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "magiview2", "layout.txt");
                }
                return filePath;
            }
            set
            {
                filePath = value;
                loaded = false;
            }
        }

        // The state of a pane: what was kept, or what the page asks for
        public static PaneState Get(string key, bool defaultOpen, double defaultSize)
        {
            EnsureLoaded();
            PaneState state;
            if (states.TryGetValue(key, out state))
            {
                PaneState copy = new PaneState();
                copy.Open = state.Open;
                copy.Size = state.Size > 0 ? state.Size : defaultSize;
                return copy;
            }
            PaneState fresh = new PaneState();
            fresh.Open = defaultOpen;
            fresh.Size = defaultSize;
            return fresh;
        }

        public static void Set(string key, bool open, double size)
        {
            EnsureLoaded();
            PaneState state;
            if (!states.TryGetValue(key, out state))
            {
                state = new PaneState();
                states[key] = state;
            }
            state.Open = open;
            if (size > 0)
            {
                state.Size = size;
            }
        }

        // Forgets the panes of a page (the key of a pane starts with the key of its page and a dot)
        public static void Forget(string page)
        {
            EnsureLoaded();
            List<string> remove = new List<string>();
            foreach (string key in states.Keys)
            {
                if (key.StartsWith(page + ".", StringComparison.Ordinal))
                {
                    remove.Add(key);
                }
            }
            foreach (string key in remove)
            {
                states.Remove(key);
            }
        }

        public static string Serialize()
        {
            StringBuilder text = new StringBuilder();
            List<string> keys = new List<string>(states.Keys);
            keys.Sort(StringComparer.Ordinal);
            foreach (string key in keys)
            {
                PaneState state = states[key];
                text.Append(key).Append(' ').Append(state.Open ? '1' : '0').Append(' ').Append(state.Size.ToString("R", CultureInfo.InvariantCulture)).Append('\n');
            }
            return text.ToString();
        }

        public static void Parse(string text)
        {
            loaded = true;
            states.Clear();
            foreach (string line in text.Split('\n'))
            {
                string[] parts = line.Trim().Split(' ');
                double size;
                if (parts.Length != 3 || (parts[1] != "0" && parts[1] != "1") || !double.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out size))
                {
                    continue;
                }
                PaneState state = new PaneState();
                state.Open = parts[1] == "1";
                state.Size = size;
                states[parts[0]] = state;
            }
        }

        // The size of a pane that is kept inside what the page allows (a file that was edited by hand, or a screen that is smaller now)
        public static double Clamp(double size, double minimum, double maximum)
        {
            if (double.IsNaN(size) || size < minimum)
            {
                return minimum;
            }
            return size > maximum ? maximum : size;
        }

        public static void Save()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                File.WriteAllText(FilePath, Serialize());
            }
            catch (Exception)
            {
            }
        }

        private static void EnsureLoaded()
        {
            if (loaded)
            {
                return;
            }
            loaded = true;
            states.Clear();
            try
            {
                if (File.Exists(FilePath))
                {
                    Parse(File.ReadAllText(FilePath));
                }
            }
            catch (Exception)
            {
            }
        }
    }
}
