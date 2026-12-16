// (not in pbrt-v4) magiview/ConsoleWindow.cs
//
// A console window for the messages and errors of the program, opened with the system's own calls (the program is a window program, with no
// console of its own). It is shown and hidden by a button of the toolbar; closing the console itself is not possible (that would end the
// program), so the button is the way to put it away.
//
// The output of the program (the warnings and errors of the renderer go to Console.Error) is kept from the start, whether the console is
// there or not, and is written to the console when it first comes up, so nothing written while it was hidden is lost.

using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace magiview
{
    // ConsoleWindow Definition
    public static class ConsoleWindow
    {
        // ConsoleWindow Public Properties
        public static bool IsVisible
        {
            get { return visible; }
        }

        // Told what is written (a viewer that has its own console pane shows it there); may be called on any thread
        public static event Action<string> Written;

        // ConsoleWindow Public Methods
        public static void Show()
        {
            Make();
            ShowWindow(GetConsoleWindow(), ShowNormal);
            visible = true;
        }

        public static void Hide()
        {
            if (made)
            {
                ShowWindow(GetConsoleWindow(), HideWindow);
            }
            visible = false;
        }

        public static void Toggle()
        {
            if (visible)
            {
                Hide();
            }
            else
            {
                Show();
            }
        }

        // The output and the errors of the program are kept from now on (called once, as the program starts)
        public static void Install()
        {
            if (installed)
            {
                return;
            }
            installed = true;
            Console.SetOut(new ConsoleLog());
            Console.SetError(new ConsoleLog());
        }

        // A line for the console
        public static void WriteLine(string line)
        {
            Install();
            Console.Error.WriteLine(line);
        }

        // A line of what the program does, with the time
        public static void Message(string line)
        {
            WriteLine(DateTime.Now.ToString("HH:mm:ss") + " " + line);
        }

        // ConsoleWindow Private Methods
        private static void Make()
        {
            if (made)
            {
                return;
            }
            Install();
            AllocConsole();
            made = true;
            IntPtr window = GetConsoleWindow();
            // (the close button and Ctrl+C of the console would end the program)
            IntPtr menu = GetSystemMenu(window, false);
            if (menu != IntPtr.Zero)
            {
                DeleteMenu(menu, CloseCommand, 0);
            }
            SetConsoleCtrlHandler(IntPtr.Zero, true);
            SetConsoleTitle("magiview console");
            // (the console is written through its own output file, as the standard streams of a window program may not be those of the new console)
            SafeFileHandle handle = CreateFile("CONOUT$", GenericRead | GenericWrite, ShareWrite, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero);
            if (!handle.IsInvalid)
            {
                StreamWriter writer = new StreamWriter(new FileStream(handle, FileAccess.Write), new UTF8Encoding(false));
                writer.AutoFlush = true;
                lock (gate)
                {
                    consoleWriter = writer;
                    // (what was written before the console was there)
                    writer.Write(kept.ToString());
                }
            }
        }

        // The writer that keeps the output: it is the Console.Out or Console.Error of the program
        private sealed class ConsoleLog : TextWriter
        {
            public override Encoding Encoding
            {
                get { return Encoding.UTF8; }
            }

            public override void Write(char value)
            {
                Write(value.ToString());
            }

            public override void Write(char[] buffer, int index, int count)
            {
                Write(new string(buffer, index, count));
            }

            public override void Write(string value)
            {
                if (value == null)
                {
                    return;
                }
                lock (gate)
                {
                    if (consoleWriter != null)
                    {
                        consoleWriter.Write(value);
                    }
                    else
                    {
                        kept.Append(value);
                        // (the oldest is dropped when it grows past a megabyte)
                        if (kept.Length > 1048576)
                        {
                            kept.Remove(0, kept.Length - 524288);
                        }
                    }
                }
                Action<string> written = Written;
                if (written != null)
                {
                    written(value);
                }
            }
        }

        // ConsoleWindow Private Members
        private const int HideWindow = 0;
        private const int ShowNormal = 5;
        private const uint CloseCommand = 0xF060;
        private const uint GenericRead = 0x80000000;
        private const uint GenericWrite = 0x40000000;
        private const uint ShareWrite = 2;
        private const uint OpenExisting = 3;
        private static readonly object gate = new object();
        private static readonly StringBuilder kept = new StringBuilder();
        private static StreamWriter consoleWriter;
        private static bool made, visible, installed;

        [DllImport("kernel32.dll")]
        private static extern bool AllocConsole();

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security, uint creation, uint flags, IntPtr template);

        [DllImport("kernel32.dll")]
        private static extern IntPtr GetConsoleWindow();

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern bool SetConsoleTitle(string title);

        [DllImport("kernel32.dll")]
        private static extern bool SetConsoleCtrlHandler(IntPtr handler, bool add);

        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr window, int command);

        [DllImport("user32.dll")]
        private static extern IntPtr GetSystemMenu(IntPtr window, bool revert);

        [DllImport("user32.dll")]
        private static extern bool DeleteMenu(IntPtr menu, uint position, uint flags);
    }
}
