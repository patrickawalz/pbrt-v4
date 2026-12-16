// (not in pbrt-v4) magiview2/App.cs
//
// The application: the culture of the numbers, the errors that nothing catches (written to %LOCALAPPDATA%/magiview2/crash.txt and to
// the console), and the main window.

using System;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Windows;
using magiview;

namespace magiview2
{
    // App Definition
    public sealed class App : Application
    {
        public string[] StartupFiles = new string[0];

        public App()
        {
            // (the renderer reads and writes its numbers in the invariant culture)
            CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
            CultureInfo.DefaultThreadCurrentUICulture = CultureInfo.InvariantCulture;
            Thread.CurrentThread.CurrentCulture = CultureInfo.InvariantCulture;
            ConsoleWindow.Install();
            ConsoleBuffer.Hook();
            ShutdownMode = ShutdownMode.OnMainWindowClose;
            DispatcherUnhandledException += (object sender, System.Windows.Threading.DispatcherUnhandledExceptionEventArgs e) =>
            {
                Report(e.Exception);
                e.Handled = true;
            };
            AppDomain.CurrentDomain.UnhandledException += (object sender, UnhandledExceptionEventArgs e) =>
            {
                Report(e.ExceptionObject as Exception);
            };
            Startup += OnStartup;
        }

        private void OnStartup(object sender, StartupEventArgs e)
        {
            Theme.Load();
            MainWindow window = new MainWindow();
            MainWindow = window;
            window.Show();
            foreach (string file in StartupFiles)
            {
                if (File.Exists(file))
                {
                    window.OpenScene(file);
                }
            }
        }

        public static void Report(Exception exception)
        {
            if (exception == null)
            {
                return;
            }
            string text = exception.GetType().Name + ": " + exception.Message + "\r\n" + exception.StackTrace;
            ConsoleWindow.WriteLine(text);
            try
            {
                string directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "magiview2");
                Directory.CreateDirectory(directory);
                File.AppendAllText(Path.Combine(directory, "crash.txt"), DateTime.Now.ToString("s") + " " + text + "\r\n");
            }
            catch (Exception)
            {
            }
        }
    }
}
