// (not in pbrt-v4) magiview/App.xaml.cs
//
// An exception that nothing catches is written to %LOCALAPPDATA%/magiview/crash.txt (and shown) before the program ends, so a window that
// does not come up can be told why.

using System;
using System.IO;
using System.Windows;

namespace magiview
{
    public partial class App : Application
    {
        public App()
        {
            // (what the program writes is kept for the console from the start)
            ConsoleWindow.Install();
            DispatcherUnhandledException += (object sender, System.Windows.Threading.DispatcherUnhandledExceptionEventArgs e) =>
            {
                // (an error of the window is shown in the console and the program goes on)
                Report(e.Exception);
                e.Handled = true;
            };
            AppDomain.CurrentDomain.FirstChanceException += (object sender, System.Runtime.ExceptionServices.FirstChanceExceptionEventArgs e) =>
            {
                Log("exception " + e.Exception.GetType().Name + ": " + e.Exception.Message);
            };
            Log("start");
            AppDomain.CurrentDomain.UnhandledException += (object sender, UnhandledExceptionEventArgs e) =>
            {
                // (an error of a thread of the renderer would end the program as soon as this returns, and the console with it: the
                // thread is held here instead, with the error written in the console and in crash.txt; the window goes on)
                Report(e.ExceptionObject as Exception);
                ConsoleWindow.WriteLine("The thread that failed is stopped; the program is kept open so that this can be read. Close the window to end it.");
                System.Threading.Thread.Sleep(System.Threading.Timeout.Infinite);
            };
            AppDomain.CurrentDomain.ProcessExit += (object sender, EventArgs e) =>
            {
                Log("exit");
            };
        }

        // A line of what the program is doing, appended to %LOCALAPPDATA%/magiview/startup.txt: a window that does not come up (or hangs)
        // leaves the last thing it did there
        public static void Log(string line)
        {
            try
            {
                string directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "magiview");
                Directory.CreateDirectory(directory);
                File.AppendAllText(Path.Combine(directory, "startup.txt"), DateTime.Now.ToString("HH:mm:ss.fff") + " " + line + "\r\n");
            }
            catch (Exception)
            {
            }
        }

        private static void Report(Exception exception)
        {
            string text = exception == null ? "(unknown)" : exception.ToString();
            try
            {
                string directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "magiview");
                Directory.CreateDirectory(directory);
                File.AppendAllText(Path.Combine(directory, "crash.txt"), DateTime.Now.ToString("s") + "\r\n" + text + "\r\n\r\n");
            }
            catch (Exception)
            {
            }
            ConsoleWindow.WriteLine(DateTime.Now.ToString("HH:mm:ss") + " error: " + text);
            ConsoleWindow.Show();
        }
    }
}
