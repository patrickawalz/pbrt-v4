// (not in pbrt-v4) magiview2/Model.cs
//
// What the program keeps for each open scene (RenderDocument: the scene text, the setup of the integrator, the halt conditions, the
// render process of the engine glue, the renders that were kept and the noise as the render went on) and for all of them (Workspace:
// the documents and the one render slot: a render uses every core, so a second render waits in the queue until the first ends).

using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using magiview;

namespace magiview2
{
    public enum JobState
    {
        Idle,
        Queued,
        Running,
        Paused,
        Done,
        Stopped,
        Failed
    }

    // RenderDocument Definition
    public sealed class RenderDocument : IDisposable
    {
        public readonly string SceneFile;
        public readonly string Name;
        public string SceneText;
        public RenderSetup Setup;
        public RenderSetup SceneSetup;
        public int Seed;
        public double HaltSpp;
        public double HaltSeconds;
        public int Threads;
        public string Priority = "Normal";
        public JobState State = JobState.Idle;
        public RenderTab Tab;
        public readonly List<RunRecord> Records = new List<RunRecord>();
        public readonly List<NoisePoint> NoiseHistory = new List<NoisePoint>();
        public OutlineItem Selected;
        public int Width;
        public int Height;
        // The colour of the latest image (R, G, B of each pixel) and the same at a quarter of the size, for the numbers that are asked often
        public float[] LatestRgb;
        public DateTime Started;
        public double LastElapsed;
        public double LastSpp;
        public string Failure = "";
        public bool Dirty;
        // The setup that the render under way was started with
        public string RunSignature = "";

        private string patchedFile;
        private bool userStopped;
        private bool pausing;
        private double lastNoiseAt = -10;
        private bool disposed;

        public event EventHandler Updated;
        public event EventHandler ImageChanged;

        public RenderDocument(string sceneFile)
        {
            SceneFile = Path.GetFullPath(sceneFile);
            Name = Path.GetFileNameWithoutExtension(sceneFile);
            SceneText = File.ReadAllText(SceneFile);
            SceneSetup = RenderSetup.FromScene(SceneText);
            Setup = SceneSetup.Clone();
            Threads = Math.Max(1, Environment.ProcessorCount);
        }

        public bool IsActive
        {
            get { return State == JobState.Running || State == JobState.Paused; }
        }

        public string StateWords
        {
            get
            {
                switch (State)
                {
                case JobState.Running:
                    return "Rendering";
                case JobState.Paused:
                    return "Paused";
                case JobState.Queued:
                    return "Queued";
                case JobState.Done:
                    return "Done";
                case JobState.Stopped:
                    return "Stopped";
                case JobState.Failed:
                    return "Failed";
                default:
                    return "Ready";
                }
            }
        }

        // The line under the name of the tab: "integralbdpt · 142 spp · 3:24"
        public string SubLine
        {
            get
            {
                string spp = LastSpp > 0 ? Ui.Number(LastSpp, "F0") + " spp · " + Ui.Duration(LastElapsed) : StateWords;
                return Setup.Integrator + " · " + spp;
            }
        }

        public string HaltWords
        {
            get
            {
                if (HaltSpp <= 0 && HaltSeconds <= 0)
                {
                    return "Halt at ∞ (until stopped)";
                }
                List<string> parts = new List<string>();
                if (HaltSpp > 0)
                {
                    parts.Add(Ui.Number(HaltSpp, "F0") + " spp");
                }
                if (HaltSeconds > 0)
                {
                    parts.Add(Ui.Duration(HaltSeconds));
                }
                return "Halt at " + string.Join(" or ", parts);
            }
        }

        // Starts the render: the scene with the setup is written next to the scene file, and the render process is given that
        public void Start()
        {
            Cleanup();
            try
            {
                string text = Setup.Apply(SceneText);
                patchedFile = RenderSetup.WriteCopy(SceneFile, text);
            }
            catch (Exception exception)
            {
                Fail("The scene could not be written for the render: " + exception.Message);
                return;
            }
            RunSignature = Setup.Signature();
            Environment.SetEnvironmentVariable("MAGI_RENDER_SEED", Seed.ToString(System.Globalization.CultureInfo.InvariantCulture));
            Tab = new RenderTab(patchedFile);
            Tab.SetThreads(Threads);
            userStopped = false;
            pausing = false;
            Failure = "";
            NoiseHistory.Clear();
            lastNoiseAt = -10;
            LastSpp = 0;
            LastElapsed = 0;
            Started = DateTime.Now;
            try
            {
                Tab.Start(int.MaxValue, 0, 0.5);
                Tab.SetThreads(Threads);
                State = JobState.Running;
            }
            catch (Exception exception)
            {
                Fail("The render process did not start: " + exception.Message);
            }
            Raise();
        }

        public void Pause()
        {
            if (Tab != null && State == JobState.Running)
            {
                pausing = true;
                Tab.Pause();
                State = JobState.Paused;
                Raise();
            }
        }

        public void Resume()
        {
            if (Tab != null && State == JobState.Paused)
            {
                pausing = false;
                Tab.Resume();
                State = JobState.Running;
                Raise();
            }
        }

        public void Stop()
        {
            if (Tab != null && IsActive)
            {
                userStopped = true;
                Tab.Stop();
            }
            else if (State == JobState.Queued)
            {
                State = JobState.Idle;
                Raise();
            }
        }

        public void SetThreads(int count)
        {
            Threads = Math.Max(1, count);
            if (Tab != null && IsActive)
            {
                Tab.SetThreads(Threads);
            }
        }

        // Takes what the render process has made since the last call; true if the image is new
        public bool Tick()
        {
            if (Tab == null || !(IsActive || Tab.IsActive))
            {
                return false;
            }
            bool changed = Tab.Poll();
            LastElapsed = Tab.Elapsed;
            LastSpp = Tab.ImageSpp;
            if (changed)
            {
                TakeImage();
            }
            bool halt = (HaltSpp > 0 && LastSpp >= HaltSpp) || (HaltSeconds > 0 && LastElapsed >= HaltSeconds);
            if (halt && IsActive && !Tab.IsStopping)
            {
                userStopped = false;
                Tab.Stop();
            }
            pbrt.RenderState state = Tab.State;
            if (state == pbrt.RenderState.Failed)
            {
                Fail(Tab.Failure ?? "The render failed.");
            }
            else if (state == pbrt.RenderState.Finished && IsActive)
            {
                State = userStopped ? JobState.Stopped : JobState.Done;
                Keep();
                Raise();
            }
            else if (state == pbrt.RenderState.Paused && State == JobState.Running)
            {
                State = JobState.Paused;
                Raise();
            }
            else if (state == pbrt.RenderState.Rendering && State == JobState.Paused && !pausing)
            {
                State = JobState.Running;
                Raise();
            }
            if (changed && ImageChanged != null)
            {
                ImageChanged(this, EventArgs.Empty);
            }
            return changed;
        }

        // The render that has ended is kept: the image, how it was made and how long it took
        public void Keep()
        {
            if (LatestRgb == null || Width == 0)
            {
                return;
            }
            RunRecord record = RunRecord.Make(Name, Setup.Summary(), LastSpp, Seed, LastElapsed, Width, Height, (float[])LatestRgb.Clone());
            record.History.AddRange(NoiseHistory);
            Records.Add(record);
        }

        public void Fail(string words)
        {
            Failure = words;
            State = JobState.Failed;
            ConsoleWindow.Message("[" + Name + "] " + words);
            Raise();
        }

        public void Dispose()
        {
            if (disposed)
            {
                return;
            }
            disposed = true;
            Cleanup();
        }

        // The render process and the copy of the scene that it was given are done with
        public void Cleanup()
        {
            if (Tab != null)
            {
                try
                {
                    Tab.Close();
                }
                catch (Exception)
                {
                }
                Tab = null;
            }
            if (patchedFile != null)
            {
                try
                {
                    File.Delete(patchedFile);
                }
                catch (Exception)
                {
                }
                patchedFile = null;
            }
        }

        public void Raise()
        {
            if (Updated != null)
            {
                Updated(this, EventArgs.Empty);
            }
        }

        // The colour of the latest image as floats, and the noise of it now and then for the chart of the noise against the time
        private void TakeImage()
        {
            pbrt.Image image = Tab.LatestImage;
            if (image == null)
            {
                return;
            }
            ChannelGroup colour = null;
            foreach (ChannelGroup group in ChannelModel.Groups(image, new string[0]))
            {
                if (group.Name.Length == 0)
                {
                    colour = group;
                    break;
                }
            }
            if (colour == null || colour.Count < 3)
            {
                return;
            }
            int width, height;
            float[] values = ChannelModel.Gather(image, colour, 1, out width, out height);
            float[] rgb = new float[3 * width * height];
            for (int i = 0; i < width * height; ++i)
            {
                rgb[3 * i] = values[i * colour.Count];
                rgb[3 * i + 1] = values[i * colour.Count + 1];
                rgb[3 * i + 2] = values[i * colour.Count + 2];
            }
            Width = width;
            Height = height;
            LatestRgb = rgb;
            if (LastElapsed - lastNoiseAt >= 2)
            {
                lastNoiseAt = LastElapsed;
                NoisePoint point = new NoisePoint();
                point.Seconds = LastElapsed;
                point.Spp = LastSpp;
                point.Noise = ImageStatistics.Noise(rgb, width, height);
                NoiseHistory.Add(point);
            }
        }
    }

    // Workspace Definition
    public sealed class Workspace
    {
        public readonly List<RenderDocument> Documents = new List<RenderDocument>();
        public int ActiveIndex = -1;

        public event EventHandler Changed;

        public RenderDocument Active
        {
            get { return ActiveIndex >= 0 && ActiveIndex < Documents.Count ? Documents[ActiveIndex] : null; }
        }

        public RenderDocument Open(string sceneFile)
        {
            RenderDocument document = new RenderDocument(sceneFile);
            Documents.Add(document);
            ActiveIndex = Documents.Count - 1;
            Raise();
            return document;
        }

        public void Close(RenderDocument document)
        {
            int index = Documents.IndexOf(document);
            if (index < 0)
            {
                return;
            }
            document.Stop();
            document.Dispose();
            Documents.RemoveAt(index);
            if (ActiveIndex >= Documents.Count)
            {
                ActiveIndex = Documents.Count - 1;
            }
            Raise();
        }

        public RenderDocument Running
        {
            get
            {
                foreach (RenderDocument document in Documents)
                {
                    if (document.IsActive)
                    {
                        return document;
                    }
                }
                return null;
            }
        }

        // Starts the render of the document, or puts it in the queue when another render is under way
        public void Submit(RenderDocument document)
        {
            RenderDocument other = Running;
            if (other != null && other != document)
            {
                document.State = JobState.Queued;
                document.Raise();
            }
            else
            {
                document.Start();
            }
            Raise();
        }

        // Takes what the renders have made; starts the next of the queue when the slot is free
        public bool Tick()
        {
            bool changed = false;
            foreach (RenderDocument document in Documents)
            {
                if (document.Tick() && document == Active)
                {
                    changed = true;
                }
            }
            if (Running == null)
            {
                RenderDocument next = null;
                foreach (RenderDocument document in Documents)
                {
                    if (document.State == JobState.Queued && (next == null || Rank(document) > Rank(next)))
                    {
                        next = document;
                    }
                }
                if (next != null)
                {
                    next.Start();
                    Raise();
                }
            }
            return changed;
        }

        public void Raise()
        {
            if (Changed != null)
            {
                Changed(this, EventArgs.Empty);
            }
        }

        public void Shutdown()
        {
            foreach (RenderDocument document in Documents)
            {
                document.Dispose();
            }
        }

        private static int Rank(RenderDocument document)
        {
            switch (document.Priority)
            {
            case "High":
                return 2;
            case "Low":
                return 0;
            default:
                return 1;
            }
        }
    }
}
