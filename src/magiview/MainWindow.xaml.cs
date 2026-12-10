// (not in pbrt-v4) magiview/MainWindow.xaml.cs
//
// A window on progressive renders. Each scene that is loaded is rendered by a process of its own (RenderWorker, renderworker.cs) and has a
// tab in the title bar (RenderTab, RenderTabHeader): the process writes its images into memory that it shares with the window
// (SharedRender, sharedrender.cs), and the window shows the image of the tab that is chosen. The buttons ask the process of that tab to
// pause, resume, stop and change its threads. The window around the film is a DockSite (src/controls/DockSite.cs): the Layers (with their
// channels), Light groups and Navigator panels dock at its sides, float, and tab together as those of Photoshop do, and the layout is kept
// between runs. A change to a light group is written to the process of the tab, which makes the image again, of a render that is running,
// paused or finished alike. A process that fails ends only its tab.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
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
            openButton.Content = Icons.Draw(Icons.OpenScene, new SolidColorBrush(Color.FromRgb(0x1E, 0x1E, 0x1E)), 18);
            StateChanged += OnStateChanged;
            // (a scene named on the command line is opened and rendered once the window is up)
            Loaded += OnLoaded;
            App.Log("window: components made");
            App.Log("window: toolbar");
            imageToolbar = new ImageToolbar(zoomPanel);
            filmHost.Children.Add(imageToolbar);
            imageToolbar.Bar.Host(filmHost);
            imageToolbar.Attach(filmHost);
            // (the importance mask: strokes and selections on the film, and the contextual bar under the tools)
            zoomPanel.Stroke += OnMaskStroke;
            zoomPanel.Selected += OnMaskSelected;
            zoomPanel.WandClicked += OnMaskWand;
            zoomPanel.BucketClicked += OnMaskBucket;
            zoomPanel.BrushRadius = imageToolbar.Options.Radius;
            zoomPanel.BrushHardness = imageToolbar.Options.Hardness;
            zoomPanel.BrushSquare = imageToolbar.Options.SquareTip;
            imageToolbar.Options.BrushChanged += (object sender, EventArgs e) =>
            {
                zoomPanel.BrushRadius = imageToolbar.Options.Radius;
                zoomPanel.BrushHardness = imageToolbar.Options.Hardness;
                zoomPanel.BrushSquare = imageToolbar.Options.SquareTip;
                ShowBrushPreview();
            };
            ShowBrushPreview();
            // (the window of the noise aware importance: a panel of the dock, made with the others)
            noisePanel = new NoiseAwarePanel();
            noisePanel.FireflyChanged += (object sender, EventArgs e) =>
            {
                if (current != null)
                {
                    current.SetNoiseSettings(noisePanel.FireflyBoost, noisePanel.FireflyGrow, noisePanel.PilotShare, noisePanel.NoiseShare, noisePanel.TailShare);
                }
            };
            imageToolbar.FillClicked += (object sender, EventArgs e) => FillMask(imageToolbar.Options.Intensity, false);
            imageToolbar.ClearClicked += (object sender, EventArgs e) => FillMask(0, true);
            imageToolbar.DeselectClicked += (object sender, EventArgs e) => ChangeSelection(false);
            imageToolbar.InvertClicked += (object sender, EventArgs e) => ChangeSelection(true);
            noisePanel.OverlayChanged += (object sender, EventArgs e) => ShowMaskOverlay();
            noisePanel.LayersChanged += (object sender, EventArgs e) =>
            {
                if (current != null && current.LatestImage != null)
                {
                    ShowImage(current.LatestImage);
                }
            };
            noisePanel.BlendChanged += (object sender, EventArgs e) =>
            {
                if (current != null)
                {
                    current.SetMaskBlend(noisePanel.Blend);
                }
            };
            zoomBar = new ZoomBar(zoomPanel);
            filmHost.Children.Add(zoomBar);
            zoomBar.Attach(filmHost);
            // (the bars of the film are there once there is a render to see: not while no scene has been opened)
            ShowFilmBars();
            MakeTabList();
            tabShadow.Strips.Add(pinnedStrip);
            tabShadow.Strips.Add(tabStrip);
            tabShadow.Body = toolbarBar;
            rulerTop.Panel = zoomPanel;
            rulerLeft.Panel = zoomPanel;
            zoomPanel.PreviewMouseMove += OnFilmMouseMove;
            zoomPanel.MouseLeave += (object sender, System.Windows.Input.MouseEventArgs e) =>
            {
                rulerTop.Mark = double.NaN;
                rulerLeft.Mark = double.NaN;
            };
            FadeUnitWithText(haltSppBox);
            FadeUnitWithText(haltTimeBox);
            FadeUnitWithText(intervalBox);
            haltSppBox.TextChanged += OnRenderOptionChanged;
            haltTimeBox.TextChanged += OnRenderOptionChanged;
            intervalBox.TextChanged += OnRenderOptionChanged;
            haltSppBox.LostFocus += (object sender, RoutedEventArgs e) => CommitHaltLimits();
            haltTimeBox.LostFocus += (object sender, RoutedEventArgs e) => CommitHaltLimits();
            haltSppBox.KeyDown += OnHaltBoxKey;
            haltTimeBox.KeyDown += OnHaltBoxKey;
            // (started before the panels: the colours of a black body in the Light groups panel need the tables of the colour matching functions)
            // The renderer is started once for the life of the window
            PBRTOptions options = new PBRTOptions();
            // (the progress bars, warnings, errors and the verbose log of the renderer go to the console of the window)
            options.quiet = false;
            options.logLevel = LogLevel.Verbose;
            pbrt.pbrt.InitPBRT(options);
            App.Log("window: renderer started");
            RenderTab.CleanOldRuns();
            App.Log("window: panels");
            zoomPanel.ContextMenuOpening += OnFilmMenuOpening;
            MakePanels();
            App.Log("window: panels made");
            threadsText.Text = pbrt.pbrt.RunningThreads().ToString(CultureInfo.InvariantCulture);
            statusTimer = new DispatcherTimer();
            statusTimer.Interval = TimeSpan.FromMilliseconds(100);
            statusTimer.Tick += OnStatusTick;
            statusTimer.Start();
        }

        // MainWindow Protected Methods
        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            ApplyBackdrop();
            systemMenu.Attach(this);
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

        // A press of the icon opens the system menu below it, and a double press closes the window, as with the icon of any window
        private void OnIconPressed(object sender, MouseButtonEventArgs e)
        {
            e.Handled = true;
            if (e.ClickCount == 2)
            {
                Close();
                return;
            }
            ShowSystemMenuBelowIcon();
        }

        // The right button on the icon opens the system menu too
        private void OnIconRightClicked(object sender, MouseButtonEventArgs e)
        {
            e.Handled = true;
            ShowSystemMenuBelowIcon();
        }

        private void ShowSystemMenuBelowIcon()
        {
            // (the system menu is the one of this window, put up by SystemMenu without the animation of the system, in the pixels of the screen)
            systemMenu.Show(this, appIcon.PointToScreen(new Point(0, appIcon.ActualHeight)));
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

        // A scene is rendered, in a process and a tab of its own, as soon as it is loaded: whether it was chosen in the dialog, dropped on
        // the window or named on the command line
        private void OpenScene(string file)
        {
            ConsoleWindow.Message("opened " + file);
            RenderTab tab = new RenderTab(file);
            RenderTabHeader header = new RenderTabHeader(tab);
            header.Selected += OnTabSelected;
            header.CloseRequested += OnTabClosed;
            header.UnpinRequested += (object sender, EventArgs e) => SetPinned(header, false);
            header.Moved += OnTabMoved;
            header.ContextMenuOpening += OnTabMenuOpening;
            tabs.Add(header);
            tabStrip.Children.Add(header);
            SelectTab(header);
            StartRender(tab);
        }

        // The render of a tab begins in a new process, with what the toolbar says now
        private void StartRender(RenderTab tab)
        {
            try
            {
                // (the halt conditions are kept by the window, which stops the render when one is reached: the process is told to go on until then)
                tab.Start(int.MaxValue, 0, Math.Max(0.05, Number(intervalBox)));
            }
            catch (Exception exception)
            {
                ConsoleWindow.WriteLine(DateTime.Now.ToString("HH:mm:ss") + " the render of " + tab.SceneFile + " could not be started: " + exception);
                ConsoleWindow.Show();
            }
            ShowState();
        }

        private void OnTabSelected(object sender, EventArgs e)
        {
            SelectTab((RenderTabHeader)sender);
        }

        // The tabs were dragged into another order: the list follows the strip
        private void OnTabMoved(object sender, EventArgs e)
        {
            SortTabs();
        }

        // The list follows the strips: the pinned tabs, then the others
        private void SortTabs()
        {
            tabs.Sort((RenderTabHeader a, RenderTabHeader b) => TabPlace(a).CompareTo(TabPlace(b)));
        }

        private int TabPlace(RenderTabHeader header)
        {
            return header.IsPinned ? pinnedStrip.Children.IndexOf(header) : 1000 + tabStrip.Children.IndexOf(header);
        }

        // The tab is closed: its process is ended and its files are deleted
        private void OnTabClosed(object sender, EventArgs e)
        {
            RenderTabHeader header = (RenderTabHeader)sender;
            int index = tabs.IndexOf(header);
            bool wasCurrent = header.Tab == current;
            header.Tab.Close();
            tabs.Remove(header);
            pinnedStrip.Children.Remove(header);
            tabStrip.Children.Remove(header);
            if (wasCurrent)
            {
                SelectTab(tabs.Count == 0 ? null : tabs[Math.Min(index, tabs.Count - 1)]);
            }
        }

        // The tab is the one that the window shows: its image, its light groups, its state
        private void SelectTab(RenderTabHeader chosen)
        {
            // (what was typed in the boxes of the tab that was shown counts)
            CommitHaltLimits();
            foreach (RenderTabHeader header in tabs)
            {
                header.IsSelected = header == chosen;
            }
            current = chosen == null ? null : chosen.Tab;
            if (chosen != null)
            {
                // (the tab is brought into view where the strip scrolls)
                (chosen.IsPinned ? pinnedStrip : tabStrip).ScrollIntoView(chosen);
            }
            ShowFilmBars();
            ShowNoiseAwareTools();
            ShowRenderOptions();
            ShowMaskOverlay();
            // (the exposure, temperature and colours of the combined image are those of the render that is shown)
            lightPanel.ViewSettings = current != null ? current.ViewSettings : null;
            filmImage.Source = null;
            navigator.Picture = null;
            bitmap = null;
            if (current != null && current.LatestImage != null)
            {
                ShowImage(current.LatestImage);
            }
            else
            {
                // (nothing rendered to show the groups of)
                lightPanel.Clear();
                layersPanel.Clear();
                histogram.Clear();
            }
            ShowStatus();
            ShowState();
        }

        // The tools and the zoom bar over the film are not shown (and cannot come to the cursor) while there is no render tab
        // The unit shown under the text of a text box (its Tag) fades out once the text is changed from the value it began with, and fades back
        // in when the text is empty again or is that first value
        private static void FadeUnitWithText(TextBox box)
        {
            string first = box.Text;
            box.TextChanged += (object sender, TextChangedEventArgs e) =>
            {
                box.ApplyTemplate();
                TextBlock unit = box.Template.FindName("unit", box) as TextBlock;
                if (unit == null)
                {
                    return;
                }
                bool plain = box.Text.Length == 0 || box.Text == first;
                System.Windows.Media.Animation.DoubleAnimation fade = new System.Windows.Media.Animation.DoubleAnimation(plain ? 1 : 0, TimeSpan.FromMilliseconds(180));
                unit.BeginAnimation(UIElement.OpacityProperty, fade);
            };
        }

        // The text of the halt and update boxes is kept in the tab that is shown: each scene has its own
        private bool showingOptions;

        private void OnRenderOptionChanged(object sender, TextChangedEventArgs e)
        {
            if (showingOptions || current == null)
            {
                return;
            }
            current.HaltSppText = haltSppBox.Text;
            current.HaltTimeText = haltTimeBox.Text;
            current.UpdateText = intervalBox.Text;
        }

        // The halt conditions count once they are entered: with Enter or by leaving the box (not with each key, as "1" on the way to "100"
        // would stop the render)
        private void CommitHaltLimits()
        {
            if (current != null)
            {
                current.HaltSppLimit = TypedNumber(haltSppBox.Text);
                current.HaltTimeLimit = TypedNumber(haltTimeBox.Text);
            }
        }

        private void OnHaltBoxKey(object sender, System.Windows.Input.KeyEventArgs e)
        {
            if (e.Key == System.Windows.Input.Key.Enter || e.Key == System.Windows.Input.Key.Return)
            {
                CommitHaltLimits();
                e.Handled = true;
            }
        }

        private static double TypedNumber(string text)
        {
            double value;
            return double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value) && value >= 0 ? value : 0;
        }

        // The boxes show what the tab has; the group of them (and the threads) is not there while no scene is open
        private void ShowRenderOptions()
        {
            renderOptions.Visibility = current != null ? Visibility.Visible : Visibility.Collapsed;
            if (current == null)
            {
                return;
            }
            showingOptions = true;
            haltSppBox.Text = current.HaltSppText;
            haltTimeBox.Text = current.HaltTimeText;
            intervalBox.Text = current.UpdateText;
            showingOptions = false;
        }

        private void ShowFilmBars()
        {
            Visibility visibility = tabs.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
            imageToolbar.Visibility = visibility;
            imageToolbar.Bar.Hosted = visibility == Visibility.Visible;
            zoomBar.Visibility = visibility;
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
            if (files == null)
            {
                return;
            }
            // (only scenes are rendered: a picture or any other file dropped on the window is told so, and is not parsed as a scene)
            foreach (string file in files)
            {
                if (string.Equals(Path.GetExtension(file), ".pbrt", StringComparison.OrdinalIgnoreCase))
                {
                    OpenScene(file);
                }
                else
                {
                    ConsoleWindow.WriteLine(DateTime.Now.ToString("HH:mm:ss") + " " + Path.GetFileName(file) + " is not a scene (.pbrt): not opened");
                    ConsoleWindow.Show();
                }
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

        // The one button: it pauses the render of the tab while it runs, resumes it while it is paused, and renders the scene again
        // (in a new process) when it has ended
        private void OnStartPause(object sender, RoutedEventArgs e)
        {
            RenderTab tab = current;
            if (tab == null)
            {
                return;
            }
            if (!tab.IsActive)
            {
                StartRender(tab);
                return;
            }
            if (tab.IsPaused)
            {
                tab.Resume();
            }
            else
            {
                tab.Pause();
            }
            ShowState();
        }

        // The button shows a play when nothing runs or the render is paused and a pause while it runs; the stop button is there while a
        // render is (running or paused)
        private void ShowState()
        {
            RenderTab tab = current;
            bool active = tab != null && tab.IsActive;
            bool running = active && !tab.IsPaused;
            startIcon.Data = Geometry.Parse(running ? Icons.Pause : Icons.Play);
            startButton.ToolTip = !active ? "Start" : (running ? "Pause" : "Resume");
            startButton.IsEnabled = tab != null && !tab.IsStopping;
            stopButton.IsEnabled = active && !tab.IsStopping;
            fewerButton.IsEnabled = active;
            moreButton.IsEnabled = active;
            saveButton.IsEnabled = tab != null && tab.LatestImage != null;
            threadsText.Text = (tab == null ? 0 : tab.Threads).ToString(CultureInfo.InvariantCulture);
        }

        private void OnStop(object sender, RoutedEventArgs e)
        {
            if (current != null && current.IsActive)
            {
                // (the pass under way is finished first)
                current.Stop();
                ShowState();
            }
        }

        private void OnFewerThreads(object sender, RoutedEventArgs e)
        {
            if (current != null && current.IsActive)
            {
                current.SetThreads(current.Threads - 1);
            }
        }

        private void OnMoreThreads(object sender, RoutedEventArgs e)
        {
            if (current != null && current.IsActive)
            {
                current.SetThreads(current.Threads + 1);
            }
        }

        private void OnExposure(object sender, EventArgs e)
        {
            if (current != null)
            {
                current.ViewSettings = lightPanel.ViewSettings;
            }
            if (current != null && current.LatestImage != null)
            {
                ShowImage(current.LatestImage);
            }
        }

        // The image that is shown goes to the clipboard
        private void CopyImage()
        {
            if (bitmap == null)
            {
                return;
            }
            try
            {
                Clipboard.SetImage(bitmap);
            }
            catch (Exception)
            {
                // (the clipboard is in use by another program)
            }
        }

        private void OnSave(object sender, RoutedEventArgs e)
        {
            if (current == null || current.LatestImage == null)
            {
                return;
            }
            SaveFileDialog dialog = new SaveFileDialog();
            dialog.Filter = "OpenEXR (*.exr)|*.exr|PNG (*.png)|*.png";
            if (dialog.ShowDialog(this) == true)
            {
                // The image as the layers are set now, with the layers
                current.LatestImage.Write(dialog.FileName, new pbrt.ImageMetadata());
            }
        }

        // Every tenth of a second: what each render process has written, and the status of the tab that is shown
        private void OnStatusTick(object sender, EventArgs e)
        {
            bool memoryLines = DateTime.UtcNow - lastMemoryLine > TimeSpan.FromSeconds(10);
            if (memoryLines)
            {
                lastMemoryLine = DateTime.UtcNow;
            }
            foreach (RenderTabHeader header in tabs)
            {
                RenderTab tab = header.Tab;
                bool changed = tab.Poll();
                header.ShowState();
                // (the halt conditions of the tab, as they are now: the render is stopped when its samples per pixel or its seconds reach one)
                if (tab.IsActive && !tab.IsStopping)
                {
                    double haltSpp = tab.HaltSppLimit;
                    double haltTime = tab.HaltTimeLimit;
                    if ((haltSpp > 0 && tab.ImageSpp >= haltSpp) || (haltTime > 0 && tab.Elapsed >= haltTime))
                    {
                        tab.Stop();
                    }
                }
                if (changed && tab == current)
                {
                    ShowImage(tab.LatestImage);
                }
                // (while a render runs, its memory is written to the console every ten seconds)
                if (memoryLines && tab.IsActive)
                {
                    ConsoleWindow.Message(string.Format(CultureInfo.InvariantCulture, "[{0}] memory: {1:F0} MB in use by the render process, {2} passes, {3:F0} s",
                                                        tab.Title, tab.ProcessMemory, tab.Passes, tab.Elapsed));
                }
            }
            ShowNoiseAwareTools();
            ShowStatus();
            ShowState();
        }

        // The selection and mask tools with their options bar, the Brush and Noise Aware windows and their menu items are there for a render that uses
        // the noise aware importance only (a window of them that is open is closed when the render shown has none, and opened again when one has)
        private void ShowNoiseAwareTools()
        {
            bool on = current != null && current.NoiseAware;
            if (on == noiseToolsShown)
            {
                return;
            }
            noiseToolsShown = on;
            imageToolbar.NoiseAware = on;
            brushMenu.IsVisible = on;
            noiseMenu.IsVisible = on;
            if (!on)
            {
                // (only a window that was open while the tools were there was opened by the user: before a render with the noise aware
                // importance has been shown the windows that the layout starts with are closed without being remembered)
                brushWasOpen = noiseToolsEverShown && dockSite.IsOpen(brushItem);
                noiseWasOpen = noiseToolsEverShown && dockSite.IsOpen(noiseItem);
                if (dockSite.IsOpen(brushItem))
                {
                    dockSite.Close(brushItem);
                }
                if (dockSite.IsOpen(noiseItem))
                {
                    dockSite.Close(noiseItem);
                }
                maskImage.Opacity = 0;
            }
            else
            {
                noiseToolsEverShown = true;
                if (brushWasOpen)
                {
                    dockSite.OpenWith(brushItem, brushPlaced ? null : layersItem);
                }
                if (noiseWasOpen)
                {
                    dockSite.OpenWith(noiseItem, noisePlaced ? null : layersItem);
                }
                ShowMaskOverlay();
            }
        }

        private bool noiseToolsShown = true, noiseToolsEverShown, brushWasOpen, noiseWasOpen;

        // The first letter of each word a capital ("generating bootstrap paths" is "Generating Bootstrap Paths")
        private static string TitleCase(string text)
        {
            char[] letters = text.ToCharArray();
            bool start = true;
            for (int i = 0; i < letters.Length; ++i)
            {
                if (letters[i] == ' ')
                {
                    start = true;
                }
                else
                {
                    if (start)
                    {
                        letters[i] = char.ToUpperInvariant(letters[i]);
                    }
                    start = false;
                }
            }
            return new string(letters);
        }

        // The cell of the state is a bar filled to the share of the stage that is done (a stage that has none shows no bar)
        private void ShowStageProgress(double fraction, bool shown)
        {
            statusFill.Visibility = shown ? Visibility.Visible : Visibility.Collapsed;
            statusFillScale.ScaleX = shown ? Math.Max(0, Math.Min(1, fraction)) : 0;
            statusCell.MinWidth = shown ? 330 : 0;
        }

        private void ShowStatus()
        {
            ShowStageProgress(0, false);
            RenderTab tab = current;
            if (tab == null)
            {
                statusText.Text = "No Render";
                fileText.Text = "";
                fileSeparator.Visibility = Visibility.Collapsed;
                return;
            }
            fileText.Text = tab.SceneFile;
            fileSeparator.Visibility = string.IsNullOrEmpty(tab.SceneFile) ? Visibility.Collapsed : Visibility.Visible;
            if (tab.State == RenderState.Failed)
            {
                statusText.Text = "Failed: " + tab.Failure;
                return;
            }
            // (before the first pass, the work that is being done and the share of it that is done: the bootstrap of mlt)
            string phase = tab.IsActive ? tab.Phase : "";
            if (phase.Length > 0)
            {
                ShowStageProgress(tab.PhaseFraction, true);
                statusText.Text = string.Format(CultureInfo.InvariantCulture, "{0}   {1:F0}%   {2}", TitleCase(phase), 100 * tab.PhaseFraction,
                                                tab.State == RenderState.Paused ? "Paused" : "Starting");
                return;
            }
            string state = tab.State == RenderState.Starting ? "Starting" : (tab.State == RenderState.Rendering ? "Rendering" : (tab.State == RenderState.Paused ? "Paused" : "Finished"));
            // The samples taken so far: those of each pixel of the image, a megasample being a million
            double pixels = bitmap != null ? (double)bitmap.PixelWidth * bitmap.PixelHeight : 0;
            double megaSamples = tab.Elapsed > 0 ? tab.ImageSpp * pixels / 1e6 / tab.Elapsed : 0;
            statusText.Text = string.Format(CultureInfo.InvariantCulture, "{0}   {1} Passes   {2:F1} s   {3:F2} Passes/s   {4:F2} MSamples/s   Image At {5:F2} Spp",
                                            state, tab.Passes, tab.Elapsed, tab.Elapsed > 0 ? tab.Passes / tab.Elapsed : 0, megaSamples, tab.ImageSpp);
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
            lightItem = new DockPanelItem("lightgroups", "Light Groups", lightPanel);
            lightItem.Icon = Icons.Light;
            navigatorItem = new DockPanelItem("navigator", "Navigator", navigator);
            navigatorItem.Icon = Icons.Navigator;
            histogram = new HistogramPanel();
            histogramItem = new DockPanelItem("histogram", "Histogram", histogram);
            histogramItem.Icon = Icons.Histogram;
            brushItem = new DockPanelItem("brush", "Brush", imageToolbar.Options);
            brushItem.Icon = Icons.BrushTool;
            noiseItem = new DockPanelItem("noiseaware", "Noise Aware", noisePanel);
            noiseItem.Icon = Icons.NoiseAware;
            // (known to the site but closed: the Window menu opens it, beside the Navigator the first time)
            dockSite.Items.Add(histogramItem);
            dockSite.Items.Add(brushItem);
            dockSite.Items.Add(noiseItem);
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
            histogramPlaced = false;
            brushPlaced = false;
            noisePlaced = false;
            foreach (DockPanelItem item in new DockPanelItem[] { lightItem, navigatorItem, layersItem, histogramItem, brushItem, noiseItem })
            {
                if (dockSite.Items.Contains(item) && item.IsOpen)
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
            string id = (string)((SystemMenuItem)sender).Tag;
            if (id == "histogram")
            {
                // (the first time it is opened it is a tab of the Navigator; after that it is opened where it was)
                dockSite.OpenWith(histogramItem, histogramPlaced ? null : navigatorItem);
                histogramPlaced = true;
                RefreshHistogram();
                return;
            }
            if (id == "brush" || id == "noiseaware")
            {
                // (the first time, a tab beside the Layers; after that it is opened where it was)
                DockPanelItem item = id == "brush" ? brushItem : noiseItem;
                if (dockSite.IsOpen(item))
                {
                    dockSite.Close(item);
                }
                else
                {
                    bool placed = id == "brush" ? brushPlaced : noisePlaced;
                    dockSite.OpenWith(item, placed ? null : layersItem);
                    brushPlaced |= id == "brush";
                    noisePlaced |= id == "noiseaware";
                }
                return;
            }
            dockSite.Toggle(id == "layers" ? layersItem : id == "lightgroups" ? lightItem : navigatorItem);
        }

        // The rulers are along the top and the left of the film when they are on: the film, and the tools over it, move in to make room
        private bool rulersShown;
        private Thickness toolbarMargin;

        private void ShowRulers(bool on)
        {
            if (on == rulersShown)
            {
                return;
            }
            rulersShown = on;
            Visibility visibility = on ? Visibility.Visible : Visibility.Collapsed;
            rulerTop.Visibility = visibility;
            rulerLeft.Visibility = visibility;
            rulerCorner.Visibility = visibility;
            zoomPanel.Margin = on ? new Thickness(18, 18, 0, 0) : new Thickness(0);
            filmGround.Margin = zoomPanel.Margin;
            if (on)
            {
                toolbarMargin = imageToolbar.Margin;
                imageToolbar.Margin = new Thickness(toolbarMargin.Left + 18, toolbarMargin.Top + 18, toolbarMargin.Right, toolbarMargin.Bottom);
            }
            else
            {
                imageToolbar.Margin = toolbarMargin;
            }
        }

        // The View menu: the zoom of the film and the rulers
        private void OnViewMenuOpened(object sender, RoutedEventArgs e)
        {
            rulersMenu.IsChecked = rulersShown;
        }

        private void OnZoomInMenu(object sender, RoutedEventArgs e)
        {
            zoomPanel.ZoomIn();
        }

        private void OnZoomOutMenu(object sender, RoutedEventArgs e)
        {
            zoomPanel.ZoomOut();
        }

        private void OnFitMenu(object sender, RoutedEventArgs e)
        {
            zoomPanel.ZoomToFit();
        }

        private void OnActualSizeMenu(object sender, RoutedEventArgs e)
        {
            zoomPanel.Zoom100Percent();
        }

        private void OnRulersMenu(object sender, RoutedEventArgs e)
        {
            ShowRulers(!rulersShown);
        }

        // The mark of the cursor on the rulers, in pixels of the image
        private void OnFilmMouseMove(object sender, System.Windows.Input.MouseEventArgs e)
        {
            if (!rulersShown || zoomPanel.ActualWidth <= 0 || zoomPanel.ActualHeight <= 0)
            {
                return;
            }
            Point at = e.GetPosition(zoomPanel);
            Rect view = zoomPanel.VisibleRect;
            rulerTop.Mark = view.X + at.X / zoomPanel.ActualWidth * view.Width;
            rulerLeft.Mark = view.Y + at.Y / zoomPanel.ActualHeight * view.Height;
        }

        private void OnWindowMenuOpened(object sender, RoutedEventArgs e)
        {
            layersMenu.IsChecked = dockSite.IsOpen(layersItem);
            lightMenu.IsChecked = dockSite.IsOpen(lightItem);
            navigatorMenu.IsChecked = dockSite.IsOpen(navigatorItem);
            histogramMenu.IsChecked = dockSite.IsOpen(histogramItem);
            brushMenu.IsChecked = dockSite.IsOpen(brushItem);
            noiseMenu.IsChecked = dockSite.IsOpen(noiseItem);
        }

        // The histogram of the picture shown (when the panel is open: it is not counted for nothing)
        private void RefreshHistogram()
        {
            if (histogramItem.IsOpen && bitmap != null && pixels != null)
            {
                histogram.SetPixels(pixels, bitmap.PixelWidth, bitmap.PixelHeight);
            }
        }

        private void OnResetLayout(object sender, RoutedEventArgs e)
        {
            DefaultLayout();
        }

        // Another row of the Layers panel: the film shows that layer or channel
        private void OnChannelChosen(object sender, EventArgs e)
        {
            if (current != null && current.LatestImage != null)
            {
                ShowImage(current.LatestImage);
            }
        }

        // A setting of a light group has changed: the render process makes the image again, and the tab shows it when it comes
        private void OnLightGroupsChanged(object sender, EventArgs e)
        {
            if (current != null)
            {
                current.LayersChanged();
            }
        }

        // The image in the window: the layer or channel that the Layers panel has chosen at the exposure of the slider, and the small
        // pictures of the panels
        private void ShowImage(pbrt.Image image)
        {
            if (image == null || current == null)
            {
                return;
            }
            LightLayers layers = current.Layers;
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
            if (!noisePanel.ShowsLayers)
            {
                // (the importance layers are listed only where the window of the noise aware importance says so)
                channelLayers.RemoveAll((ChannelLayer layer) => layer.Title == "Importance");
            }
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
            RefreshHistogram();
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
            LightLayers layers = current.Layers;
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
            if (zoomPanel.IsBuildingSelection && !(e.OriginalSource is TextBox))
            {
                // (the piecewise selection that is half made: Enter closes it, Escape drops it)
                if (key == System.Windows.Input.Key.Enter || key == System.Windows.Input.Key.Return)
                {
                    zoomPanel.CommitPolygon();
                    e.Handled = true;
                    return;
                }
                if (key == System.Windows.Input.Key.Escape)
                {
                    zoomPanel.CancelSelection();
                    e.Handled = true;
                    return;
                }
            }
            if (System.Windows.Input.Keyboard.Modifiers == (System.Windows.Input.ModifierKeys.Control | System.Windows.Input.ModifierKeys.Shift) && key == System.Windows.Input.Key.I && !(e.OriginalSource is TextBox))
            {
                ChangeSelection(true);
                e.Handled = true;
                return;
            }
            if (System.Windows.Input.Keyboard.Modifiers == System.Windows.Input.ModifierKeys.Shift && (key == System.Windows.Input.Key.OemOpenBrackets || key == System.Windows.Input.Key.OemCloseBrackets) && !(e.OriginalSource is TextBox))
            {
                imageToolbar.Options.ChangeHardness(key == System.Windows.Input.Key.OemOpenBrackets ? -10 : 10);
                e.Handled = true;
                return;
            }
            if (System.Windows.Input.Keyboard.Modifiers == System.Windows.Input.ModifierKeys.Shift && key == System.Windows.Input.Key.S && !(e.OriginalSource is TextBox))
            {
                imageToolbar.CycleShape();
                e.Handled = true;
                return;
            }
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
                else if (key == System.Windows.Input.Key.D && !(e.OriginalSource is TextBox))
                {
                    ChangeSelection(false);
                    e.Handled = true;
                }
                else if (key == System.Windows.Input.Key.A && !(e.OriginalSource is TextBox))
                {
                    SelectAll();
                    e.Handled = true;
                }
                else if (key == System.Windows.Input.Key.W)
                {
                    RenderTabHeader open = HeaderOf(current);
                    if (open != null)
                    {
                        OnTabClosed(open, EventArgs.Empty);
                    }
                    e.Handled = true;
                }
                else if (key == System.Windows.Input.Key.O)
                {
                    OnOpen(null, null);
                }
                else if (key == System.Windows.Input.Key.R)
                {
                    ShowRulers(!rulersShown);
                }
                else if (key == System.Windows.Input.Key.S)
                {
                    OnSave(null, null);
                }
                else if (key == System.Windows.Input.Key.C && !(e.OriginalSource is TextBox))
                {
                    CopyImage();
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
                else if (key == System.Windows.Input.Key.B)
                {
                    imageToolbar.Mode = ZoomPanelMode.Paint;
                }
                else if (key == System.Windows.Input.Key.E)
                {
                    imageToolbar.Mode = ZoomPanelMode.Erase;
                }
                else if (key == System.Windows.Input.Key.S)
                {
                    imageToolbar.Mode = ZoomPanelMode.Select;
                }
                else if (key == System.Windows.Input.Key.W)
                {
                    imageToolbar.Mode = ZoomPanelMode.Wand;
                }
                else if (key == System.Windows.Input.Key.G)
                {
                    imageToolbar.Mode = ZoomPanelMode.Bucket;
                }
                else if (key == System.Windows.Input.Key.OemOpenBrackets)
                {
                    imageToolbar.Options.GrowBrush(0.8);
                }
                else if (key == System.Windows.Input.Key.OemCloseBrackets)
                {
                    imageToolbar.Options.GrowBrush(1.25);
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
            // (every render process is ended)
            foreach (RenderTabHeader header in tabs)
            {
                header.Tab.Close();
            }
        }

        // The tab of a render
        private RenderTabHeader HeaderOf(RenderTab tab)
        {
            foreach (RenderTabHeader header in tabs)
            {
                if (header.Tab == tab)
                {
                    return header;
                }
            }
            return null;
        }

        // The button at the right of the strip that lists all the tabs, shown while they do not fit
        private void MakeTabList()
        {
            IconButton list = new IconButton(Icons.Chevron, "All Renders", 24);
            list.Click += OnTabList;
            tabListHost.Child = list;
            EventHandler overflow = (object sender, EventArgs e) =>
            {
                tabListHost.Visibility = tabStrip.IsOverflowing || pinnedStrip.IsOverflowing ? Visibility.Visible : Visibility.Collapsed;
            };
            tabStrip.OverflowChanged += overflow;
            pinnedStrip.OverflowChanged += overflow;
        }

        private void OnTabList(object sender, EventArgs e)
        {
            ContextMenu menu = ThemedMenu.Create();
            foreach (RenderTabHeader header in tabs)
            {
                RenderTabHeader shown = header;
                MenuItem entry = ThemedMenu.Entry(header.Tab.Title.Replace("_", "__"), null, "", true, () => SelectTab(shown));
                System.Windows.Shapes.Ellipse dot = new System.Windows.Shapes.Ellipse();
                dot.Width = 8;
                dot.Height = 8;
                dot.Fill = header.StateBrush;
                entry.Icon = dot;
                if (header.Tab == current)
                {
                    entry.FontWeight = FontWeights.SemiBold;
                }
                menu.Items.Add(entry);
            }
            menu.PlacementTarget = tabListHost;
            menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
            menu.IsOpen = true;
        }

        // The menu of the film, made as it is opened: the image is copied or saved, the view fitted or set to 100%, and the folder of the scene shown
        private void OnFilmMenuOpening(object sender, ContextMenuEventArgs e)
        {
            RenderTab tab = current;
            bool hasImage = tab != null && tab.LatestImage != null;
            ContextMenu menu = ThemedMenu.Create();
            // The right button inside the selection (with a tool of the importance mask): what can be done with it comes first, as in Photoshop
            bool masks = zoomPanel.ZoomMode == ZoomPanelMode.Select || zoomPanel.ZoomMode == ZoomPanelMode.Wand || zoomPanel.ZoomMode == ZoomPanelMode.Bucket || zoomPanel.ZoomMode == ZoomPanelMode.Paint || zoomPanel.ZoomMode == ZoomPanelMode.Erase;
            bool inside = masks && tab != null && tab.Mask != null && e.CursorLeft >= 0 && InsideSelection(Mouse.GetPosition(zoomPanel));
            if (inside)
            {
                menu.Items.Add(ThemedMenu.Entry("_Fill with the Brush Intensity", Icons.FillSelection, "", true, () => FillMask(imageToolbar.Options.Intensity, false)));
                menu.Items.Add(ThemedMenu.Entry("_Erase the Mask in the Selection", Icons.EraserTool, "", true, () => FillMask(0, false)));
                menu.Items.Add(ThemedMenu.Line());
                menu.Items.Add(ThemedMenu.Entry("Select _Inverse", Icons.InvertSelection, "Ctrl+Shift+I", true, () => ChangeSelection(true)));
                menu.Items.Add(ThemedMenu.Entry("_Deselect", Icons.DeselectRegion, "Ctrl+D", true, () => ChangeSelection(false)));
                menu.Items.Add(ThemedMenu.Line());
            }
            menu.Items.Add(ThemedMenu.Entry("Copy _Image", Icons.Copy, "Ctrl+C", hasImage, () => CopyImage()));
            menu.Items.Add(ThemedMenu.Entry("_Save Image...", Icons.Save, "Ctrl+S", hasImage, () => OnSave(null, null),
                                            new SolidColorBrush(Color.FromRgb(0x00, 0x78, 0xD4)), false));
            menu.Items.Add(ThemedMenu.Line());
            menu.Items.Add(ThemedMenu.Entry("Zoom _In", Icons.Plus, "Ctrl++", hasImage, () => zoomPanel.ZoomIn()));
            menu.Items.Add(ThemedMenu.Entry("Zoom _Out", Icons.Minus, "Ctrl+-", hasImage, () => zoomPanel.ZoomOut()));
            menu.Items.Add(ThemedMenu.Entry("_Fit to Window", Icons.Fit, "Ctrl+0", hasImage, () => zoomPanel.ZoomToFit()));
            menu.Items.Add(ThemedMenu.Entry("_Actual Size", Icons.ActualSize, "Ctrl+1", hasImage, () => zoomPanel.Zoom100Percent()));
            menu.Items.Add(ThemedMenu.Line());
            menu.Items.Add(ThemedMenu.Entry("Open in File _Explorer", Icons.OpenInExplorer, "", tab != null && tab.SceneFile != null && File.Exists(tab.SceneFile), () =>
            {
                System.Diagnostics.Process.Start("explorer.exe", "/select,\"" + tab.SceneFile + "\"");
            }));
            // (opened here, at the pointer: handing it to the ContextMenu property while the event is under way shows the menu of the click before)
            zoomPanel.ContextMenu = menu;
            menu.PlacementTarget = zoomPanel;
            menu.Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint;
            menu.IsOpen = true;
            e.Handled = true;
        }

        // The menu of a tab, made as it is opened (what can be done depends on the render)
        private void OnTabMenuOpening(object sender, ContextMenuEventArgs e)
        {
            RenderTabHeader header = (RenderTabHeader)sender;
            RenderTab tab = header.Tab;
            int place = tabs.IndexOf(header);
            ContextMenu menu = ThemedMenu.Create();
            // (a render is acted on as the toolbar does: the tab is the one that is shown first)
            menu.Items.Add(ThemedMenu.Entry(tab.IsActive ? (tab.IsPaused ? "_Resume" : "_Pause") : "_Start", tab.IsActive && !tab.IsPaused ? Icons.Pause : Icons.Play, "", !tab.IsStopping, () =>
            {
                SelectTab(header);
                OnStartPause(null, null);
            }, new SolidColorBrush(Color.FromRgb(0x2E, 0x9B, 0x3E)), true));
            menu.Items.Add(ThemedMenu.Entry("S_top", Icons.Stop, "", tab.IsActive && !tab.IsStopping, () =>
            {
                SelectTab(header);
                OnStop(null, null);
            }, new SolidColorBrush(Color.FromRgb(0xD1, 0x34, 0x38)), true));
            menu.Items.Add(ThemedMenu.Line());
            menu.Items.Add(ThemedMenu.Entry("_Save Image...", Icons.Save, "Ctrl+S", tab.LatestImage != null, () =>
            {
                SelectTab(header);
                OnSave(null, null);
            }, new SolidColorBrush(Color.FromRgb(0x00, 0x78, 0xD4)), false));
            menu.Items.Add(ThemedMenu.Entry("Copy _Image", Icons.Copy, "Ctrl+C", tab.LatestImage != null, () =>
            {
                SelectTab(header);
                CopyImage();
            }));
            menu.Items.Add(ThemedMenu.Line());
            menu.Items.Add(ThemedMenu.Entry("_Close", Icons.Close, "Ctrl+W", true, () => OnTabClosed(header, EventArgs.Empty)));
            menu.Items.Add(ThemedMenu.Entry("Close _Other Tabs", null, "", tabs.Count > 1, () => CloseTabs(header, 0)));
            menu.Items.Add(ThemedMenu.Entry("Close Tabs to the _Right", null, "", place < tabs.Count - 1, () => CloseTabs(header, 1)));
            menu.Items.Add(ThemedMenu.Entry("Close _All Tabs", Icons.CloseAll, "", true, () => CloseTabs(header, 2)));
            menu.Items.Add(ThemedMenu.Line());
            menu.Items.Add(ThemedMenu.Entry(header.IsPinned ? "Un_pin Tab" : "_Pin Tab", Icons.Pin, "", true, () => SetPinned(header, !header.IsPinned)));
            menu.Items.Add(ThemedMenu.Line());
            menu.Items.Add(ThemedMenu.Entry("Copy Full _Path", null, "", tab.SceneFile != null, () =>
            {
                try
                {
                    Clipboard.SetText(tab.SceneFile);
                }
                catch (Exception)
                {
                    // (the clipboard is in use by another program)
                }
            }));
            menu.Items.Add(ThemedMenu.Entry("Open in File _Explorer", Icons.OpenInExplorer, "", tab.SceneFile != null && File.Exists(tab.SceneFile), () =>
            {
                System.Diagnostics.Process.Start("explorer.exe", "/select,\"" + tab.SceneFile + "\"");
            }));
            header.ContextMenu = menu;
        }

        // Tabs are closed: all but the one (0), those after it (1), or all (2)
        private void CloseTabs(RenderTabHeader from, int which)
        {
            RenderTabHeader[] all = tabs.ToArray();
            int place = tabs.IndexOf(from);
            for (int i = 0; i < all.Length; ++i)
            {
                bool close = which == 2 || (which == 0 && all[i] != from) || (which == 1 && i > place);
                if (close)
                {
                    OnTabClosed(all[i], EventArgs.Empty);
                }
            }
        }

        // A pinned tab moves to the end of the pinned ones at the left, and a tab that is unpinned to the start of the others
        private void SetPinned(RenderTabHeader header, bool pinned)
        {
            if (header.IsPinned == pinned)
            {
                return;
            }
            pinnedStrip.Children.Remove(header);
            tabStrip.Children.Remove(header);
            header.IsPinned = pinned;
            if (pinned)
            {
                pinnedStrip.Children.Add(header);
            }
            else
            {
                tabStrip.Children.Insert(0, header);
            }
            SortTabs();
            (pinned ? pinnedStrip : tabStrip).ScrollIntoView(header);
        }

        // MainWindow Private Members
        // The importance mask: a stroke of the brush goes to the mask of the scene that is shown, and what changed goes to the render (the file the
        // render reads) and to the red overlay, at most every 50 milliseconds
        private void OnMaskStroke(Point at, PaintPhase phase, double pressure, bool inverted)
        {
            PaintOptionsBar options = imageToolbar.Options;
            if (phase == PaintPhase.Begin)
            {
                // (the start of a stroke, whatever happens to it: no line is drawn from where the last one ended, or from where it never was; the end of
                // the pen that erases erases, and the stroke stays what it began as)
                strokeOpen = false;
                strokeErase = zoomPanel.ZoomMode == ZoomPanelMode.Erase || inverted;
            }
            if (current == null || !current.EnsureMask(noisePanel.Blend))
            {
                return;
            }
            if (phase != PaintPhase.End)
            {
                strokePressure = pressure;
            }
            Point target = at;
            if (strokeOpen && phase != PaintPhase.End && options.Smoothing > 0)
            {
                // (the stroke follows the pen a part of the way, and catches up when the pen is lifted)
                double follow = 1 - 0.95 * options.Smoothing;
                target = new Point(lastStroke.X + (at.X - lastStroke.X) * follow, lastStroke.Y + (at.Y - lastStroke.Y) * follow);
            }
            double radius = options.Radius * (options.PressureChangesSize ? Math.Max(0.05, strokePressure) : 1);
            double value = strokeErase ? 0 : options.Intensity * (options.PressureChangesIntensity ? strokePressure : 1);
            // (the first point that is painted of a stroke is a dab, and the line goes from there: a stroke that could not start, because the mask was not
            // there yet, starts at its first move)
            current.Mask.Stroke(strokeOpen ? lastStroke : target, target, !strokeOpen, radius, value, options.Hardness, options.Spacing, options.SquareTip);
            strokeOpen = phase != PaintPhase.End;
            lastStroke = target;
            if (phase == PaintPhase.End || DateTime.UtcNow - lastMaskFlush > TimeSpan.FromMilliseconds(50))
            {
                FlushMask();
            }
        }

        // The stroke that the brush window shows: the painter of the mask draws a wave with the settings (a large brush is shown smaller, and with
        // the pen pressure on, the stroke swells and thins as a pen would make it)
        private void ShowBrushPreview()
        {
            PaintOptionsBar options = imageToolbar.Options;
            int width = PaintOptionsBar.PreviewWidth, height = PaintOptionsBar.PreviewHeight;
            MaskPainter painter = new MaskPainter(width, height);
            double radius = Math.Min(options.Radius, 0.4 * height);
            Point previous = new Point(0, 0);
            const int steps = 80;
            for (int i = 0; i <= steps; ++i)
            {
                double t = (double)i / steps;
                Point at = new Point(14 + t * (width - 28), 0.5 * height + 0.2 * height * Math.Sin(2 * Math.PI * t));
                double pressure = options.PressureChangesSize || options.PressureChangesIntensity ? 0.3 + 0.7 * Math.Sin(Math.PI * t) : 1;
                double shown = radius * (options.PressureChangesSize ? Math.Max(0.05, pressure) : 1);
                double value = options.Intensity * (options.PressureChangesIntensity ? pressure : 1);
                painter.Stroke(i == 0 ? at : previous, at, i == 0, shown, value, options.Hardness, options.Spacing, options.SquareTip);
                previous = at;
            }
            byte[] grey = new byte[width * height];
            for (int i = 0; i < grey.Length; ++i)
            {
                grey[i] = (byte)(255 - painter.Pixels[i]);
            }
            options.SetPreview(grey);
        }

        private void OnMaskSelected(SelectionShape shape, Point[] points, SelectionCombine combine)
        {
            if (current == null || !current.EnsureMask(noisePanel.Blend))
            {
                return;
            }
            current.Mask.Select(shape, points, combine);
            ShowSelection();
        }

        // Whether the point of the panel is in the selection: CursorLeft and CursorTop of a menu are in the space of the element that was hit, so the pointer
        // is asked for the place in the panel, the same place that every selection tool takes its point from. A pixel of the selection within 4 pixels of the
        // screen counts, as the selection of the wand has holes where the film is noisy
        private bool InsideSelection(Point panelPoint)
        {
            if (current == null || current.Mask == null)
            {
                return false;
            }
            Point at = zoomPanel.PanelToImage(panelPoint);
            Point next = zoomPanel.PanelToImage(new Point(panelPoint.X + 1, panelPoint.Y));
            double imagePerScreen = Math.Max(1e-6, Math.Abs(next.X - at.X));
            int radius = (int)Math.Min(64, Math.Ceiling(4 * imagePerScreen));
            return current.Mask.Contains(at) || current.Mask.ContainsNear(at, radius);
        }

        // The paint bucket: inside the selection it fills the selection with the intensity of the brush, anywhere else (or with no selection) the whole film
        private void OnMaskBucket(Point at)
        {
            if (current == null || !current.EnsureMask(noisePanel.Blend))
            {
                return;
            }
            double value = imageToolbar.Options.Intensity;
            if (current.Mask.SelectionActive && InsideSelection(Mouse.GetPosition(zoomPanel)))
            {
                current.Mask.Fill(value);
            }
            else
            {
                current.Mask.FillAll(value);
            }
            FlushMask();
        }

        // The wand: the pixels of the film that are like the one clicked are selected (as the film shows them, with the tolerance and the contiguity of
        // the window of the tool)
        private void OnMaskWand(Point at, SelectionCombine combine)
        {
            if (current == null || bitmap == null || pixels == null || !current.EnsureMask(noisePanel.Blend))
            {
                return;
            }
            current.Mask.SelectSimilar(pixels, bitmap.PixelWidth, bitmap.PixelHeight, at, imageToolbar.Options.Tolerance, imageToolbar.Options.Contiguous, combine);
            ShowSelection();
        }

        // The selection is inverted, or taken away
        // The whole image is selected (what is not selected, inverted, once nothing is)
        private void SelectAll()
        {
            if (current == null || !current.NoiseAware)
            {
                return;
            }
            if (current == null || !current.EnsureMask(noisePanel.Blend))
            {
                return;
            }
            current.Mask.Deselect();
            current.Mask.Invert();
            ShowSelection();
        }

        private void ChangeSelection(bool invert)
        {
            if (current == null || !current.EnsureMask(noisePanel.Blend))
            {
                return;
            }
            if (invert)
            {
                current.Mask.Invert();
            }
            else
            {
                current.Mask.Deselect();
            }
            ShowSelection();
        }

        // The selection (or, with everything, the whole image) is set to a value
        private void FillMask(double value, bool everything)
        {
            if (current == null || !current.EnsureMask(noisePanel.Blend))
            {
                return;
            }
            if (everything)
            {
                current.Mask.Clear();
            }
            else
            {
                current.Mask.Fill(value);
            }
            FlushMask();
        }

        private void FlushMask()
        {
            lastMaskFlush = DateTime.UtcNow;
            if (current == null || current.Mask == null)
            {
                return;
            }
            int x, y, width, height;
            byte[] block;
            if (!current.Mask.TakeChanges(out x, out y, out width, out height, out block))
            {
                return;
            }
            current.WriteMask(block, x, y, width, height);
            EnsureOverlay();
            current.Mask.DrawOverlay(current.MaskOverlay, x, y, width, height, 1.0);
            imageToolbar.SetContext(current.Mask.SelectionActive, current.Mask.IsPainted);
        }

        private void EnsureOverlay()
        {
            if (current.MaskOverlay == null)
            {
                current.MaskOverlay = new WriteableBitmap(current.Mask.Width, current.Mask.Height, 96, 96, PixelFormats.Pbgra32, null);
                current.Mask.DrawOverlay(current.MaskOverlay, 0, 0, current.Mask.Width, current.Mask.Height, 1.0);
            }
            ShowMaskOverlay();
        }

        // The overlay and the selection of the scene that is shown (none for a scene without a mask)
        private void ShowMaskOverlay()
        {
            maskImage.Source = current == null ? null : current.MaskOverlay;
            maskImage.Opacity = noisePanel.ShowsOverlay ? 0.6 : 0;
            ShowSelection();
        }

        // The marching ants of the selection of the scene that is shown, and the buttons for what can be done with it
        private void ShowSelection()
        {
            bool has = current != null && current.Mask != null;
            zoomPanel.SetSelectionOutline(has && current.Mask.SelectionActive ? current.Mask.Outline() : null);
            imageToolbar.SetContext(has && current.Mask.SelectionActive, has && current.Mask.IsPainted);
        }

        private bool strokeOpen, strokeErase;
        private double strokePressure = 1;
        private NoiseAwarePanel noisePanel;
        private Point lastStroke;
        private DateTime lastMaskFlush = DateTime.MinValue;
        private ImageToolbar imageToolbar;
        private ZoomBar zoomBar;
        private readonly List<RenderTabHeader> tabs = new List<RenderTabHeader>();
        private RenderTab current;
        private DateTime lastMemoryLine = DateTime.MinValue;
        private WriteableBitmap bitmap;
        private byte[] pixels;
        private const int ThumbnailWidth = 96;
        private LayersPanel layersPanel;
        private LightGroupsPanel lightPanel;
        private Navigator navigator;
        private DockPanelItem layersItem, lightItem, navigatorItem, histogramItem, brushItem, noiseItem;
        private bool brushPlaced, noisePlaced;
        private HistogramPanel histogram;
        private bool histogramPlaced;
        private readonly DispatcherTimer statusTimer;
    }
}
