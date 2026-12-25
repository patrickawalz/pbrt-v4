// (not in pbrt-v4) renderworker.cs
//
// RenderWorker: the process that renders one scene for a viewer. The viewer starts it with the scene and the path of the header file
// of a SharedRender (sharedrender.cs); it reads the scene, renders it with a RenderSession and puts what the viewer shows in the
// shared files: the image every time the session makes one, the passes and the seconds, the light layers. What the viewer asks (pause,
// resume, stop, threads, the settings of the light layers, an image now) it takes from the same header.
//
// When the render has ended the process stays, with the film, so that the viewer can still change the light layers and have the image
// made again; it ends when the viewer says so, or when the viewer is gone. Its output goes to the viewer by its standard streams.
//
//     viewer:  (process) program --render <scene file> <header file>
//     here:    RenderWorker.Run(sceneFile, headerFile)

using System;
using System.Diagnostics;
using System.IO;
using System.Threading;

namespace pbrt
{
    using static pbrt;

    // RenderWorker Definition
    public static class RenderWorker
    {
        // RenderWorker Public Methods
        public static int Run(string sceneFile, string headerFile)
        {
            SharedRender shared = SharedRender.Open(headerFile);
            shared.RenderProcess = Environment.ProcessId;
            shared.State = RenderState.Starting;
            // (an error of a thread that nothing catches ends the process: the viewer is told what it was before it does)
            AppDomain.CurrentDomain.UnhandledException += (object sender, UnhandledExceptionEventArgs e) =>
            {
                string words = e.ExceptionObject is Exception ? ((Exception)e.ExceptionObject).GetType().Name + ": " + ((Exception)e.ExceptionObject).Message : "unknown error";
                shared.Message = words.Length > 900 ? words.Substring(0, 900) : words;
                shared.State = RenderState.Failed;
            };
            try
            {
                PBRTOptions options = new PBRTOptions();
                options.quiet = false;
                options.logLevel = LogLevel.Verbose;
                if (shared.ThreadsWanted > 0)
                {
                    options.nThreads = shared.ThreadsWanted;
                }
                // (a viewer that has a seed to give says it in this variable of the process)
                int seedWanted;
                if (int.TryParse(Environment.GetEnvironmentVariable("MAGI_RENDER_SEED"), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out seedWanted))
                {
                    options.seed = seedWanted;
                }
                InitPBRT(options);
                // (the work before the first pass, the bootstrap of mlt among it, is told to the viewer; the bar of the passes is not)
                ProgressReporter.Progress = (string title, double fraction) =>
                {
                    if (title != "Rendering")
                    {
                        shared.PhaseFraction = fraction;
                        shared.Phase = fraction >= 1 ? "" : title;
                    }
                };
                Console.WriteLine("reading " + sceneFile);
                Directory.SetCurrentDirectory(Path.GetDirectoryName(Path.GetFullPath(sceneFile)));
                BasicScene scene = new BasicScene();
                BasicSceneBuilder builder = new BasicSceneBuilder(scene);
                ParseFiles(builder, new string[] { Path.GetFileName(sceneFile) });
                Console.WriteLine("scene read, rendering");
                RenderSession session = new RenderSession();
                session.HaltSpp = shared.HaltSpp;
                session.HaltTime = shared.HaltTime;
                session.DevelopInterval = Math.Max(0.05, shared.DevelopInterval);
                Worker worker = new Worker(shared, session);
                session.Developed += worker.OnDeveloped;
                session.NoiseAwareDeclared += (RenderSession declared) =>
                {
                    shared.LuminanceScaleOfRender = declared.LuminanceScale;
                    shared.NoiseAware = true;
                };
                session.UserMask = worker.ReadUserMask;
                session.NoiseSettings = worker.ReadNoiseSettings;
                RenderSession.Next = session;
                worker.StartControl();
                RenderCPU(scene);
                worker.Ended();
                Console.WriteLine("render ended");
                // (the film is still there: the settings of the light layers can make an image of it until the viewer is done with it)
                while (!shared.Quit && worker.ViewerThere())
                {
                    Thread.Sleep(50);
                }
                return 0;
            }
            catch (Exception exception)
            {
                Console.Error.WriteLine("error: " + exception);
                string text = exception.GetType().Name + ": " + exception.Message;
                shared.Message = text.Length > 900 ? text.Substring(0, 900) : text;
                shared.State = RenderState.Failed;
                return 1;
            }
        }

        // RenderWorker Private Types
        private sealed class Worker
        {
            public Worker(SharedRender shared, RenderSession session)
            {
                this.shared = shared;
                this.session = session;
                knownRequests = shared.DevelopRequests;
            }

            // (on the film thread of the session) There is a new image
            public void OnDeveloped(RenderSession developed)
            {
                lock (sync)
                {
                    if (!layersPublished)
                    {
                        shared.PublishLayers(LightLayers.Scene);
                        layersPublished = true;
                    }
                    shared.Publish(developed.LatestImage, developed.LatestImageSpp, developed.Passes, developed.Elapsed, RunningThreads());
                }
            }

            // (on a thread of the render) The mask that the viewer has painted, if it is new
            public bool ReadUserMask(out float[] mask, out float blend)
            {
                return shared.ReadMask(ref knownMask, out mask, out blend);
            }

            int knownMask;

            // (on a thread of the render) The firefly settings that the viewer has set, if they are new
            public bool ReadNoiseSettings(out float boost, out int grow, out float pilot, out float noise, out float tail)
            {
                bool changed = shared.ReadNoiseSettings(ref knownNoise, out boost, out grow, out pilot, out noise, out tail);
                if (changed)
                {
                    session.LuminanceScaleWanted = shared.LuminanceScaleWanted;
                    session.PathOutliersWanted = shared.PathOutliersWanted;
                }
                return changed;
            }

            int knownNoise;

            public void StartControl()
            {
                Thread control = new Thread(ControlLoop);
                control.IsBackground = true;
                control.Name = "control";
                control.Start();
            }

            public void Ended()
            {
                ended = true;
                lock (sync)
                {
                    shared.SetStatus(session.Passes, session.Elapsed, RunningThreads());
                    shared.State = RenderState.Finished;
                }
            }

            public bool ViewerThere()
            {
                int id = shared.ViewerProcess;
                if (id == 0)
                {
                    return true;
                }
                try
                {
                    return !Process.GetProcessById(id).HasExited;
                }
                catch (Exception)
                {
                    return false;
                }
            }

            // What the viewer asks, every twentieth of a second
            private void ControlLoop()
            {
                int knownSettings = 0;
                Stopwatch sinceViewerCheck = Stopwatch.StartNew();
                while (true)
                {
                    Thread.Sleep(20);
                    if (shared.Quit)
                    {
                        Environment.Exit(0);
                    }
                    if (sinceViewerCheck.ElapsedMilliseconds > 1000)
                    {
                        sinceViewerCheck.Restart();
                        if (!ViewerThere())
                        {
                            Environment.Exit(0);
                        }
                    }
                    bool settings = shared.ReadLayerSettings(LightLayers.Scene, ref knownSettings);
                    int requests = shared.DevelopRequests;
                    bool again = settings || requests != knownRequests;
                    knownRequests = requests;
                    if (!ended)
                    {
                        if (session.IsRendering)
                        {
                            if (shared.StopRequested)
                            {
                                session.Stop();
                            }
                            if (shared.PauseRequested != session.IsPaused)
                            {
                                if (shared.PauseRequested)
                                {
                                    session.Pause();
                                }
                                else
                                {
                                    session.Resume();
                                }
                            }
                            int wanted = shared.ThreadsWanted;
                            if (wanted > 0 && wanted != session.Threads)
                            {
                                session.Threads = wanted;
                            }
                            lock (sync)
                            {
                                shared.State = session.IsPaused ? RenderState.Paused : RenderState.Rendering;
                                shared.SetStatus(session.Passes, session.Elapsed, RunningThreads());
                            }
                            if (again)
                            {
                                session.RequestDevelop();
                            }
                        }
                    }
                    else if (again && session.Film != null)
                    {
                        // (the film thread of a render that has ended is gone: the image is made here)
                        lock (sync)
                        {
                            double spp = session.LatestImageSpp;
                            Image image = session.Film.GetImage(new ImageMetadata(), spp > 0 ? (float)(session.SplatUnit / spp) : 0, LightLayers.Scene);
                            shared.Publish(image, spp, session.Passes, session.Elapsed, RunningThreads());
                        }
                    }
                }
            }

            private readonly SharedRender shared;
            private readonly RenderSession session;
            private readonly object sync = new object();
            private volatile bool ended;
            private bool layersPublished;
            private int knownRequests;
        }
    }
}
