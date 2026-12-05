// (not in pbrt-v4) magiview/MainWindow.xaml.cs
//
// A window on a progressive render. It holds a RenderSession (progressive.cs): the render runs on a thread of the window's, the
// session's film thread makes an image at the interval asked for, and the window shows it. The buttons are the session's
// Pause(), Resume(), Stop() and Threads. The window around the film is a DockSite (src/controls/DockSite.cs): the Layers (with their channels), Light groups
// and Navigator panels dock at its sides, float, and tab together as those of Photoshop do, and the layout is kept between runs.
// A change to a light group asks the session for a new image, of a render that is running, paused or finished alike.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;
using controls;
using pbrt;

namespace magiview
{
    public partial class MainWindow : Window
    {
        public MainWindow()
        {
            // The numbers of scene files and images are read and written the same on every machine
            CultureInfo.DefaultThreadCurrentCulture = CultureInfo.InvariantCulture;
            Thread.CurrentThread.CurrentCulture = CultureInfo.InvariantCulture;
            App.Log("window: InitializeComponent");
            InitializeComponent();
            StateChanged += OnStateChanged;
            // (a scene named on the command line is opened and rendered once the window is up)
            Loaded += OnLoaded;
            App.Log("window: components made");
            App.Log("window: toolbar");
            imageToolbar = new ImageToolbar(zoomPanel);
            filmHost.Children.Add(imageToolbar);
            imageToolbar.Attach(filmHost);
            ZoomBar zoomBar = new ZoomBar(zoomPanel);
            filmHost.Children.Add(zoomBar);
            zoomBar.Attach(filmHost);
            // (started before the panels: the colours of a black body in the Light groups panel need the tables of the colour matching functions)
            // The renderer is started once for the life of the window
            PBRTOptions options = new PBRTOptions();
            // (the progress bars, warnings, errors and the verbose log of the renderer go to the console of the window)
            options.quiet = false;
            options.logLevel = LogLevel.Verbose;
            pbrt.pbrt.InitPBRT(options);
            App.Log("window: renderer started");
            App.Log("window: panels");
            MakePanels();
            App.Log("window: panels made");
            threadsText.Text = pbrt.pbrt.RunningThreads().ToString(CultureInfo.InvariantCulture);
            statusTimer = new DispatcherTimer();
            statusTimer.Interval = TimeSpan.FromMilliseconds(250);
            statusTimer.Tick += OnStatusTick;
            statusTimer.Start();
        }

        // MainWindow Protected Methods
        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            ApplyBackdrop();
            HwndSource source = HwndSource.FromHwnd(new WindowInteropHelper(this).Handle);
            if (source != null)
            {
                source.AddHook(OnWindowMessage);
            }
        }

        // MainWindow Private Methods
        // The backdrop is made again when the theme, the colours or the composition of the desktop change
        private IntPtr OnWindowMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            const int WM_SETTINGCHANGE = 0x001A;
            const int WM_THEMECHANGED = 0x031A;
            const int WM_DWMCOMPOSITIONCHANGED = 0x031E;
            const int WM_DWMCOLORIZATIONCOLORCHANGED = 0x0320;
            if (message == WM_SETTINGCHANGE || message == WM_THEMECHANGED || message == WM_DWMCOMPOSITIONCHANGED || message == WM_DWMCOLORIZATIONCOLORCHANGED)
            {
                Dispatcher.BeginInvoke(new Action(ApplyBackdrop));
            }
            return IntPtr.Zero;
        }

        // The backdrop of the system (acrylic) shows through the translucent parts of the window; where there is none, the window is solid
        private void ApplyBackdrop()
        {
            bool applied = WindowBackdropHelper.SetBackdrop(this, BackdropType.TransientWindow, false, null, 0.0);
            WindowBackdropHelper.SetCornerPreference(this, WindowCornerPreference.Round);
            WindowBackdropHelper.SetTitleBarColors(this, Colors.Transparent);
            App.Log("window: backdrop " + (applied ? "applied" : "not applied"));
        }

        // A maximised window overhangs the screen by the width of its frame
        private void OnStateChanged(object sender, EventArgs e)
        {
            rootGrid.Margin = WindowState == WindowState.Maximized ? new Thickness(SystemParameters.WindowResizeBorderThickness.Left + 1) : new Thickness(0);
        }

        private void OnOpen(object sender, RoutedEventArgs e)
        {
            OpenFileDialog dialog = new OpenFileDialog();
            dialog.Filter = "pbrt scenes (*.pbrt)|*.pbrt|All files (*.*)|*.*";
            if (dialog.ShowDialog(this) == true)
            {
                OpenScene(dialog.FileName);
            }
        }

        // A scene is rendered as soon as it is loaded, whether it was chosen in the dialog, dropped on the window or named on the command line
        private void OpenScene(string file)
        {
            if (session != null)
            {
                return;
            }
            sceneFile = file;
            ConsoleWindow.Message("opened " + file);
            statusText.Text = "Scene:";
            fileText.Text = sceneFile;
            ShowState();
            OnStart(this, new RoutedEventArgs());
        }

        private void OnConsole(object sender, RoutedEventArgs e)
        {
            ConsoleWindow.Toggle();
            ConsoleWindow.Message("console " + (ConsoleWindow.IsVisible ? "shown" : "hidden"));
            consoleButton.Background = ConsoleWindow.IsVisible ? DockTheme.ButtonHover : Brushes.Transparent;
            consoleButton.ToolTip = ConsoleWindow.IsVisible ? "Hide Console" : "Show Console";
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            string[] arguments = Environment.GetCommandLineArgs();
            if (arguments.Length > 1 && File.Exists(arguments[1]))
            {
                OpenScene(Path.GetFullPath(arguments[1]));
            }
        }

        private void OnDropFile(object sender, DragEventArgs e)
        {
            string[] files = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (files != null && files.Length > 0)
            {
                OpenScene(files[0]);
            }
        }

        private static double Number(TextBox box)
        {
            double value;
            if (!double.TryParse(box.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) || value < 0)
            {
                value = 0;
                box.Text = "0";
            }
            return value;
        }

        private void OnStart(object sender, RoutedEventArgs e)
        {
            if (sceneFile == null || session != null)
            {
                return;
            }
            RenderSession started = new RenderSession();
            started.HaltSpp = (int)Number(haltSppBox);
            started.HaltTime = Number(haltTimeBox);
            started.DevelopInterval = Math.Max(0.05, Number(intervalBox));
            started.Developed += OnDeveloped;
            session = started;
            // The light groups are those of this scene alone (the table is the process's: the groups, and the count of the lights made
            // in each, of an earlier scene would stay in it, a "default" that a light of that scene was in among them)
            LightLayers.Scene.Reset();
            ended = null;
            string file = sceneFile;
            renderThread = new Thread(() =>
            {
                // The scene is read and rendered here; the session is this render's
                // (an error of the scene or the render is written to the console, and the program goes on)
                try
                {
                    ConsoleWindow.Message("parsing " + file);
                    Directory.SetCurrentDirectory(Path.GetDirectoryName(file));
                    BasicScene scene = new BasicScene();
                    BasicSceneBuilder builder = new BasicSceneBuilder(scene);
                    pbrt.pbrt.ParseFiles(builder, new string[] { file });
                    ConsoleWindow.Message("scene read, rendering");
                    RenderSession.Next = started;
                    pbrt.pbrt.RenderCPU(scene);
                }
                catch (Exception exception)
                {
                    ConsoleWindow.WriteLine(DateTime.Now.ToString("HH:mm:ss") + " error in " + file + ": " + exception);
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        ConsoleWindow.Show();
                        consoleButton.Background = DockTheme.ButtonHover;
                        consoleButton.ToolTip = "Hide Console";
                    }));
                }
                Dispatcher.BeginInvoke(new Action(OnRenderEnded));
            });
            renderThread.IsBackground = true;
            renderThread.Name = "render";
            renderThread.Start();
            openButton.IsEnabled = false;
            ShowState();
            fewerButton.IsEnabled = true;
            moreButton.IsEnabled = true;
            saveButton.IsEnabled = true;
        }

        private void OnRenderEnded()
        {
            // The session is kept: its film still makes images when a layer changes
            ended = session;
            ConsoleWindow.Message("render ended");
            session = null;
            stopping = false;
            openButton.IsEnabled = true;
            ShowState();
            if (ended.LatestImage != null)
            {
                ShowImage(ended.LatestImage);
            }
        }

        // The one button: it starts the render, pauses it while it runs and resumes it while it is paused
        private void OnStartPause(object sender, RoutedEventArgs e)
        {
            if (session == null)
            {
                OnStart(sender, e);
                return;
            }
            if (session.IsPaused)
            {
                session.Resume();
            }
            else
            {
                session.Pause();
            }
            ShowState();
        }

        // The button shows a play when nothing runs or the render is paused and a pause while it runs; the stop button is there while a
        // render is (running or paused)
        private void ShowState()
        {
            bool running = session != null && !session.IsPaused;
            startIcon.Data = Geometry.Parse(running ? Icons.Pause : Icons.Play);
            startIcon.Fill = running ? Brushes.Transparent : startIcon.Stroke;
            startButton.ToolTip = session == null ? "Start" : (running ? "Pause" : "Resume");
            startButton.IsEnabled = session == null ? sceneFile != null : !stopping;
            stopButton.IsEnabled = session != null && !stopping;
        }

        private void OnStop(object sender, RoutedEventArgs e)
        {
            if (session != null)
            {
                // (the pass under way is finished first)
                stopping = true;
                session.Stop();
                ShowState();
            }
        }

        private void OnFewerThreads(object sender, RoutedEventArgs e)
        {
            if (session != null)
            {
                session.Threads = session.Threads - 1;
            }
        }

        private void OnMoreThreads(object sender, RoutedEventArgs e)
        {
            if (session != null)
            {
                session.Threads = session.Threads + 1;
            }
        }

        private void OnExposure(object sender, EventArgs e)
        {
            RenderSession shown = session ?? ended;
            if (shown != null)
            {
                ShowImage(shown.LatestImage);
            }
        }

        private void OnSave(object sender, RoutedEventArgs e)
        {
            RenderSession shown = session ?? ended;
            if (shown == null || shown.LatestImage == null)
            {
                return;
            }
            SaveFileDialog dialog = new SaveFileDialog();
            dialog.Filter = "OpenEXR (*.exr)|*.exr|PNG (*.png)|*.png";
            if (dialog.ShowDialog(this) == true)
            {
                // The image as the layers are set now, with the layers
                shown.LatestImage.Write(dialog.FileName, new pbrt.ImageMetadata());
            }
        }

        private void OnStatusTick(object sender, EventArgs e)
        {
            threadsText.Text = pbrt.pbrt.RunningThreads().ToString(CultureInfo.InvariantCulture);
            // (while a render runs, its memory is written to the console every ten seconds: a render that ends with no message can be
            // read from the last of these)
            if (session != null && DateTime.UtcNow - lastMemoryLine > TimeSpan.FromSeconds(10))
            {
                lastMemoryLine = DateTime.UtcNow;
                ConsoleWindow.Message(string.Format(CultureInfo.InvariantCulture, "memory: {0:F0} MB in use by the process, {1:F0} MB managed, {2} full collections, {3} passes, {4:F0} s",
                                                    System.Diagnostics.Process.GetCurrentProcess().WorkingSet64 / 1048576.0, GC.GetTotalMemory(false) / 1048576.0,
                                                    GC.CollectionCount(2), session.Passes, session.Elapsed));
            }
            RenderSession shown = session ?? ended;
            if (shown == null || shown.Film == null)
            {
                return;
            }
            string state = session == null ? "Finished" : (session.IsPaused ? "Paused" : "Rendering");
            // The samples taken so far: those of each pixel of the image, a megasample being a million
            double pixels = bitmap != null ? (double)bitmap.PixelWidth * bitmap.PixelHeight : 0;
            double megaSamples = shown.Elapsed > 0 ? shown.LatestImageSpp * pixels / 1e6 / shown.Elapsed : 0;
            statusText.Text = string.Format(CultureInfo.InvariantCulture, "{0}   {1} Passes   {2:F1} s   {3:F2} Passes/s   {4:F2} MSamples/s   Image At {5:F2} Spp",
                                            state, shown.Passes, shown.Elapsed, shown.Elapsed > 0 ? shown.Passes / shown.Elapsed : 0,
                                            megaSamples, shown.LatestImageSpp);
            fileText.Text = sceneFile;
        }

        // (on the session's film thread) There is a new image
        private void OnDeveloped(RenderSession developed)
        {
            // One update at a time: an image that comes while the window is still drawing the last is shown with the next
            if (Interlocked.Exchange(ref showing, 1) == 0)
            {
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    ShowImage(developed.LatestImage);
                    Interlocked.Exchange(ref showing, 0);
                }));
            }
        }

        // The panels, docked as the layout kept from the last run says, or by default
        private void MakePanels()
        {
            layersPanel = new LayersPanel();
            layersPanel.SelectionChanged += OnChannelChosen;
            lightPanel = new LightGroupsPanel();
            lightPanel.Changed += OnLightGroupsChanged;
            lightPanel.ViewChanged += OnExposure;
            navigator = new Navigator();
            navigator.Attach(zoomPanel);
            layersItem = new DockPanelItem("layers", "Layers", layersPanel);
            layersItem.Icon = Icons.Layers;
            lightItem = new DockPanelItem("lightgroups", "Light groups", lightPanel);
            lightItem.Icon = Icons.Light;
            navigatorItem = new DockPanelItem("navigator", "Navigator", navigator);
            navigatorItem.Icon = Icons.Navigator;
            dockSite.Center = filmHost;
            App.Log("panels: default layout");
            DefaultLayout();
            App.Log("panels: layout file");
            if (File.Exists(LayoutFile))
            {
                try
                {
                    dockSite.RestoreLayout(File.ReadAllText(LayoutFile));
                }
                catch (Exception)
                {
                    DefaultLayout();
                }
            }
        }

        private void DefaultLayout()
        {
            // (the panels are docked, or put back, in their places: Light groups at the left, Navigator over Layers at the right)
            foreach (DockPanelItem item in new DockPanelItem[] { lightItem, navigatorItem, layersItem })
            {
                if (dockSite.Items.Contains(item))
                {
                    dockSite.Close(item);
                }
            }
            dockSite.Add(lightItem, DockSide.Left, 0);
            dockSite.Add(navigatorItem, DockSide.Right, 0);
            dockSite.Add(layersItem, DockSide.Right, 1);
        }

        private static string LayoutFile
        {
            get
            {
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "magiview", "layout.txt");
            }
        }

        private void OnPanelMenu(object sender, RoutedEventArgs e)
        {
            string id = (string)((MenuItem)sender).Tag;
            dockSite.Toggle(id == "layers" ? layersItem : id == "lightgroups" ? lightItem : navigatorItem);
        }

        private void OnWindowMenuOpened(object sender, RoutedEventArgs e)
        {
            layersMenu.IsChecked = dockSite.IsOpen(layersItem);
            lightMenu.IsChecked = dockSite.IsOpen(lightItem);
            navigatorMenu.IsChecked = dockSite.IsOpen(navigatorItem);
        }

        private void OnResetLayout(object sender, RoutedEventArgs e)
        {
            DefaultLayout();
        }

        private void OnExit(object sender, RoutedEventArgs e)
        {
            Close();
        }

        // Another row of the Layers panel: the film shows that layer or channel
        private void OnChannelChosen(object sender, EventArgs e)
        {
            RenderSession shown = session ?? ended;
            if (shown != null)
            {
                ShowImage(shown.LatestImage);
            }
        }

        // A setting of a light group has changed: a new image, of a render that runs, is paused or has ended
        private void OnLightGroupsChanged(object sender, EventArgs e)
        {
            if (session != null)
            {
                session.RequestDevelop();
            }
            else if (ended != null && ended.Film != null)
            {
                // (the film thread of a render that has ended is gone: the film is still, and the image is made here)
                double spp = ended.LatestImageSpp;
                ShowImage(ended.Film.GetImage(new pbrt.ImageMetadata(), spp > 0 ? (float)(ended.SplatUnit / spp) : 0, LightLayers.Scene));
            }
        }

        // The image in the window: the layer or channel that the Layers panel has chosen at the exposure of the slider, and the small
        // pictures of the panels
        private void ShowImage(pbrt.Image image)
        {
            if (image == null)
            {
                return;
            }
            LightLayers layers = LightLayers.Scene;
            List<string> lightNames = new List<string>();
            if (layers.Count > 1)
            {
                for (int i = 0; i < layers.Count; ++i)
                {
                    lightNames.Add(layers[i].name);
                }
            }
            List<ChannelGroup> groups = ChannelModel.Groups(image, lightNames);
            // (the groups that no light is in are black: not listed)
            for (int i = groups.Count - 1; i >= 0; --i)
            {
                if (groups[i].IsLightGroup)
                {
                    int layer = layers.Index(groups[i].Name);
                    if (layers[layer].lights == 0)
                    {
                        groups.RemoveAt(i);
                    }
                }
            }
            List<ChannelLayer> channelLayers = ChannelModel.Layers(groups);
            if (!layersPanel.Has(channelLayers))
            {
                layersPanel.SetLayers(channelLayers);
            }
            lightPanel.SetLayers(layers);
            float exposure = (float)Math.Pow(2, lightPanel.Exposure);
            ChannelGroup chosen = layersPanel.SelectedGroup;
            if (chosen == null)
            {
                return;
            }
            int width, height;
            float[] values = ChannelModel.Gather(image, chosen, 1, out width, out height);
            if (bitmap == null || bitmap.PixelWidth != width || bitmap.PixelHeight != height)
            {
                bitmap = new WriteableBitmap(width, height, 96, 96, PixelFormats.Bgr32, null);
                pixels = new byte[4 * width * height];
                filmImage.Source = bitmap;
                navigator.Picture = bitmap;
            }
            float low, high;
            ChannelModel.Map(values, width * height, chosen, layersPanel.SelectedComponent, exposure, pixels, out low, out high, lightPanel.Gain);
            bitmap.WritePixels(new Int32Rect(0, 0, width, height), pixels, 4 * width, 0);
            if (chosen.Display == ChannelDisplay.Range || chosen.Display == ChannelDisplay.Signed)
            {
                layersPanel.SetInfo(string.Format(CultureInfo.InvariantCulture, "{0}: black {1:G4}, white {2:G4}", chosen.Title, low, high));
            }
            else
            {
                layersPanel.SetInfo(chosen.Title);
            }
            ShowThumbnails(image, groups, exposure);
        }

        // The small picture of each row of the Layers panel (a layer, or a channel of it) and of each light group
        private void ShowThumbnails(pbrt.Image image, List<ChannelGroup> groups, float exposure)
        {
            int step = Math.Max(1, image.Resolution().x / ThumbnailWidth);
            ChannelGroup gathered = null;
            float[] values = null;
            int width = 0, height = 0;
            for (int row = 0; row < layersPanel.RowCount; ++row)
            {
                ChannelGroup group = layersPanel.RowGroup(row);
                if (group != gathered)
                {
                    values = ChannelModel.Gather(image, group, step, out width, out height);
                    gathered = group;
                }
                byte[] small = new byte[4 * width * height];
                float low, high;
                ChannelModel.Map(values, width * height, group, layersPanel.RowComponent(row), exposure, small, out low, out high, lightPanel.Gain);
                layersPanel.SetThumbnail(row, width, height, small);
            }
            LightLayers layers = LightLayers.Scene;
            for (int layer = 0; layer < layers.Count; ++layer)
            {
                // (a scene of one light group has no channels of groups: the colour is its picture)
                ChannelGroup match = null;
                foreach (ChannelGroup group in groups)
                {
                    if (layers.Count == 1 ? group.IsComposite : group.IsLightGroup && group.Name == layers[layer].name)
                    {
                        match = group;
                    }
                }
                if (match == null)
                {
                    continue;
                }
                float[] layerValues = ChannelModel.Gather(image, match, step, out width, out height);
                byte[] small = new byte[4 * width * height];
                float low, high;
                ChannelModel.Map(layerValues, width * height, match, -1, exposure, small, out low, out high, lightPanel.Gain);
                lightPanel.SetThumbnail(layer, width, height, small);
            }
        }

        // The keys of Photoshop: Ctrl 0 fits, Ctrl 1 is 100%, Ctrl + and Ctrl - go a zoom level in and out; H, Z and M choose
        // what the left button does and the arrows move the image (not while a number is being typed)
        private void OnPreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
        {
            System.Windows.Input.Key key = e.Key;
            if (System.Windows.Input.Keyboard.Modifiers == System.Windows.Input.ModifierKeys.Control)
            {
                if (key == System.Windows.Input.Key.D0 || key == System.Windows.Input.Key.NumPad0)
                {
                    zoomPanel.ZoomToFit();
                }
                else if (key == System.Windows.Input.Key.D1 || key == System.Windows.Input.Key.NumPad1)
                {
                    zoomPanel.Zoom100Percent();
                }
                else if (key == System.Windows.Input.Key.OemPlus || key == System.Windows.Input.Key.Add)
                {
                    zoomPanel.ZoomIn();
                }
                else if (key == System.Windows.Input.Key.OemMinus || key == System.Windows.Input.Key.Subtract)
                {
                    zoomPanel.ZoomOut();
                }
                else
                {
                    return;
                }
            }
            else if (System.Windows.Input.Keyboard.Modifiers == System.Windows.Input.ModifierKeys.None && !(e.OriginalSource is TextBox))
            {
                if (key == System.Windows.Input.Key.H)
                {
                    imageToolbar.Mode = ZoomPanelMode.Move;
                }
                else if (key == System.Windows.Input.Key.Z)
                {
                    imageToolbar.Mode = ZoomPanelMode.Zoom;
                }
                else if (key == System.Windows.Input.Key.M)
                {
                    imageToolbar.Mode = ZoomPanelMode.Rectangle;
                }
                else if (key == System.Windows.Input.Key.Left)
                {
                    zoomPanel.MoveBy(120, 0);
                }
                else if (key == System.Windows.Input.Key.Right)
                {
                    zoomPanel.MoveBy(-120, 0);
                }
                else if (key == System.Windows.Input.Key.Up)
                {
                    zoomPanel.MoveBy(0, 120);
                }
                else if (key == System.Windows.Input.Key.Down)
                {
                    zoomPanel.MoveBy(0, -120);
                }
                else
                {
                    return;
                }
            }
            else
            {
                return;
            }
            e.Handled = true;
        }

        private void OnClosing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            statusTimer.Stop();
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(LayoutFile));
                File.WriteAllText(LayoutFile, dockSite.SaveLayout());
            }
            catch (Exception)
            {
                // (a layout that cannot be kept is not worth stopping the window from closing for)
            }
            if (session != null)
            {
                session.Stop();
                renderThread.Join(5000);
            }
        }

        // MainWindow Private Members
        private ImageToolbar imageToolbar;
        private string sceneFile;
        private RenderSession session, ended;
        private DateTime lastMemoryLine = DateTime.MinValue;
        private bool stopping;
        private Thread renderThread;
        private WriteableBitmap bitmap;
        private byte[] pixels;
        private int showing;
        private const int ThumbnailWidth = 96;
        private LayersPanel layersPanel;
        private LightGroupsPanel lightPanel;
        private Navigator navigator;
        private DockPanelItem layersItem, lightItem, navigatorItem;
        private readonly DispatcherTimer statusTimer;
    }
}
