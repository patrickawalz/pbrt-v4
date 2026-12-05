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
            DispatcherUnhandledException += (object sender, System.Windows.Threading.DispatcherUnhandledExceptionEventArgs e) =>
            {
                Report(e.Exception);
            };
            AppDomain.CurrentDomain.FirstChanceException += (object sender, System.Runtime.ExceptionServices.FirstChanceExceptionEventArgs e) =>
            {
                Log("exception " + e.Exception.GetType().Name + ": " + e.Exception.Message);
            };
            Log("start");
            AppDomain.CurrentDomain.UnhandledException += (object sender, UnhandledExceptionEventArgs e) =>
            {
                Report(e.ExceptionObject as Exception);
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
            MessageBox.Show(text, "magiview");
        }
    }
}
