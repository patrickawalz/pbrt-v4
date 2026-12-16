// (not in pbrt-v4) magiview2/Program.cs
//
// The entry of the program. With "--render <scene file> <header file>" the program is a render process of a viewer (RenderWorker) and
// has no window; otherwise it is the viewer, with the scene files that were named (if any) opened.

using System;

namespace magiview2
{
    // Program Definition
    public static class Program
    {
        [STAThread]
        public static int Main(string[] arguments)
        {
            if (arguments.Length >= 3 && arguments[0] == "--render")
            {
                return pbrt.RenderWorker.Run(arguments[1], arguments[2]);
            }
            App application = new App();
            application.StartupFiles = arguments;
            return application.Run();
        }
    }
}
