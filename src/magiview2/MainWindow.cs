// (not in pbrt-v4) magiview2/MainWindow.cs
//
// The window, laid out as the image editors are: the title bar with the menus and the tabs of the renders, the options bar (the render's
// controls, the hint of the tool, the workspace), the toolbar at the left, the page, and the status bar with the zoom. It owns the
// workspace (the renders that are open), takes what the render processes have made every tenth of a second, and tells the page.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using System.Windows.Threading;
using magiview;

namespace magiview2
{
    public enum RailPage
    {
        Setup,
        Scene,
        Queue,
        Farm,
        Console,
        Settings
    }

    public enum WorkMode
    {
        Render,
        LightMix,
        Compare,
        Mask
    }

    // MainWindow Definition
    public sealed class MainWindow : Window
    {
        public readonly Workspace Workspace = new Workspace();
        public readonly ImagePipeline Pipeline = new ImagePipeline();
        public RailPage Page = RailPage.Setup;
        public WorkMode Mode = WorkMode.Render;

        private readonly Grid root = new Grid();
        private Border pageHost;
        private StackPanel tabStrip;
        private readonly Dictionary<string, ViewBase> views = new Dictionary<string, ViewBase>();
        private readonly List<FluentButton> toolButtons = new List<FluentButton>();
        private readonly List<ViewTool> toolOrder = new List<ViewTool>();
        private readonly DispatcherTimer timer = new DispatcherTimer();
        private FluentButton pauseButton;
        private FluentButton stopButton;
        private FluentButton restartButton;
        private Stepper threadsStepper;
        private Border haltBox;
        private TextBlock haltText;
        private Dropdown workspaceBox;
        private Border toolBar;
        private TextBlock toolHint;
        private StatusBar status;
        private CommandPalette palette;
        private ViewBase currentView;
        private int tickCount;
        private bool refreshing;

        public MainWindow()
        {
            Title = "Magiview 2";
            // The size comes from the working area of the screen (what the taskbar leaves), so the title bar is always on the screen
            Rect area = SystemParameters.WorkArea;
            Width = Math.Min(1440, Math.Floor(area.Width * 0.82));
            Height = Math.Min(900, Math.Floor(area.Height * 0.84));
            MinWidth = Math.Min(900, area.Width);
            MinHeight = Math.Min(600, area.Height);
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = area.Left + Math.Max(0, (area.Width - Width) / 2);
            Top = area.Top + Math.Max(0, (area.Height - Height) / 2);
            Background = Theme.Transparent;
            Foreground = Theme.Text;
            FontFamily = Theme.Font;
            FontSize = Theme.TextSize;
            AllowDrop = true;
            try
            {
                Icon = new BitmapImage(new Uri("pack://application:,,,/magiview.ico"));
            }
            catch (Exception)
            {
            }
            WindowChrome chrome = new WindowChrome();
            chrome.GlassFrameThickness = new Thickness(-1);
            chrome.CaptionHeight = 40;
            chrome.ResizeBorderThickness = new Thickness(6);
            chrome.UseAeroCaptionButtons = true;
            WindowChrome.SetWindowChrome(this, chrome);
            Build();
            Content = root;
            SourceInitialized += (object sender, EventArgs e) => ApplyBackdrop();
            Drop += OnDropFile;
            Closing += OnClosing;
            PreviewKeyDown += OnPreviewKeyDown;
            Workspace.Changed += (object sender, EventArgs e) => { RebuildTabs(); RefreshCommands(); };
            Theme.Changed += (object sender, EventArgs e) => Dispatcher.Invoke(Rethemed);
            timer.Interval = TimeSpan.FromMilliseconds(100);
            timer.Tick += OnTimer;
            timer.Start();
            ShowPage();
        }

        public RenderDocument Document
        {
            get { return Workspace.Active; }
        }

        // Opens a scene file in a new tab
        public RenderDocument OpenScene(string file)
        {
            try
            {
                RenderDocument document = Workspace.Open(file);
                document.Updated += (object sender, EventArgs e) => { RebuildTabs(); RefreshCommands(); NotifyDocument(); };
                document.ImageChanged += (object sender, EventArgs e) => { };
                ConsoleWindow.Message("opened " + file);
                Activate(document);
                return document;
            }
            catch (Exception exception)
            {
                MessageBox.Show(this, "The scene could not be opened:\n" + exception.Message, "Magiview 2", MessageBoxButton.OK, MessageBoxImage.Warning);
                return null;
            }
        }

        public void Activate(RenderDocument document)
        {
            int index = Workspace.Documents.IndexOf(document);
            if (index < 0)
            {
                return;
            }
            Workspace.ActiveIndex = index;
            Pipeline.Bitmap = null;
            RebuildTabs();
            RefreshCommands();
            NotifyDocument();
            RefreshImage();
        }

        public void SetPage(RailPage page)
        {
            Page = page;
            ShowPage();
        }

        public void SetMode(WorkMode mode)
        {
            Mode = mode;
            Page = RailPage.Setup;
            ShowPage();
        }

        // Starts the render of the active scene (or queues it)
        public void StartRender()
        {
            RenderDocument document = Document;
            if (document == null)
            {
                OpenDialog();
                return;
            }
            document.Setup.Normalise();
            Workspace.Submit(document);
            RefreshCommands();
        }

        public void RefreshImage()
        {
            if (refreshing)
            {
                return;
            }
            refreshing = true;
            try
            {
                if (Pipeline.Update(Document) && currentView != null)
                {
                    currentView.ImageChanged();
                }
            }
            catch (Exception exception)
            {
                App.Report(exception);
            }
            finally
            {
                refreshing = false;
            }
        }

        public void NotifyDocument()
        {
            if (currentView != null)
            {
                currentView.DocumentChanged();
            }
            if (status != null)
            {
                status.Refresh(Document, Pipeline);
            }
        }

        public void OpenDialog()
        {
            Microsoft.Win32.OpenFileDialog dialog = new Microsoft.Win32.OpenFileDialog();
            dialog.Filter = "Scene files (*.pbrt)|*.pbrt|All files (*.*)|*.*";
            dialog.Multiselect = true;
            if (dialog.ShowDialog(this) == true)
            {
                foreach (string file in dialog.FileNames)
                {
                    OpenScene(file);
                }
            }
        }

        public void SaveImage()
        {
            if (Pipeline.Bitmap == null)
            {
                return;
            }
            Microsoft.Win32.SaveFileDialog dialog = new Microsoft.Win32.SaveFileDialog();
            dialog.Filter = "PNG image (*.png)|*.png";
            dialog.FileName = (Document != null ? Document.Name : "render") + ".png";
            if (dialog.ShowDialog(this) == true)
            {
                PngBitmapEncoder encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(Pipeline.Bitmap));
                using (FileStream stream = File.Create(dialog.FileName))
                {
                    encoder.Save(stream);
                }
                ConsoleWindow.Message("saved " + dialog.FileName);
            }
        }

        // The page that the rail and the mode ask for
        public ViewBase View(string key)
        {
            ViewBase view;
            if (!views.TryGetValue(key, out view))
            {
                switch (key)
                {
                case "render":
                    view = new RenderView(this);
                    break;
                case "scene":
                    view = new SceneView(this);
                    break;
                case "queue":
                    view = new QueueView(this);
                    break;
                case "farm":
                    view = new FarmView(this);
                    break;
                case "lightmix":
                    view = new LightMixView(this);
                    break;
                case "compare":
                    view = new CompareView(this);
                    break;
                case "mask":
                    view = new MaskView(this);
                    break;
                default:
                    view = new SettingsView(this);
                    break;
                }
                views[key] = view;
            }
            return view;
        }

        // Window: building
        private void Build()
        {
            root.Background = Theme.Transparent;
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(40) });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(46) });
            root.RowDefinitions.Add(new RowDefinition());
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(28) });
            Grid title = BuildTitleBar();
            Grid.SetRow(title, 0);
            root.Children.Add(title);
            Border options = BuildOptionsBar();
            Grid.SetRow(options, 1);
            root.Children.Add(options);
            Grid body = new Grid();
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            body.ColumnDefinitions.Add(new ColumnDefinition());
            toolBar = BuildToolBar();
            body.Children.Add(toolBar);
            pageHost = new Border();
            pageHost.Background = Theme.Background;
            pageHost.BorderBrush = Theme.Stroke;
            pageHost.BorderThickness = new Thickness(0, 0, 0, 0);
            Grid.SetColumn(pageHost, 1);
            body.Children.Add(pageHost);
            Grid.SetRow(body, 2);
            root.Children.Add(body);
            status = new StatusBar(this);
            Grid.SetRow(status, 3);
            root.Children.Add(status);
            palette = new CommandPalette(this);
        }

        private Grid BuildTitleBar()
        {
            Grid bar = new Grid();
            bar.Background = Theme.Transparent;
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(44) });
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            bar.ColumnDefinitions.Add(new ColumnDefinition());
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(146) });
            Image icon = new Image();
            try
            {
                icon.Source = new BitmapImage(new Uri("pack://application:,,,/magiview_icon.png"));
            }
            catch (Exception)
            {
            }
            icon.Width = 20;
            icon.Height = 20;
            icon.HorizontalAlignment = HorizontalAlignment.Center;
            bar.Children.Add(icon);
            StackPanel menus = Ui.Horizontal();
            menus.VerticalAlignment = VerticalAlignment.Center;
            menus.Margin = new Thickness(0, 0, 14, 0);
            menus.Children.Add(new MenuButton("File", MenuFile));
            menus.Children.Add(new MenuButton("View", MenuView));
            menus.Children.Add(new MenuButton("Render", MenuRender));
            menus.Children.Add(new MenuButton("Window", MenuWindow));
            menus.Children.Add(new MenuButton("Help", MenuHelp));
            WindowChrome.SetIsHitTestVisibleInChrome(menus, true);
            Grid.SetColumn(menus, 1);
            bar.Children.Add(menus);
            tabStrip = new StackPanel();
            tabStrip.Orientation = Orientation.Horizontal;
            tabStrip.VerticalAlignment = VerticalAlignment.Bottom;
            WindowChrome.SetIsHitTestVisibleInChrome(tabStrip, true);
            Grid.SetColumn(tabStrip, 2);
            bar.Children.Add(tabStrip);
            Border search = new Border();
            search.Width = 230;
            search.Height = 30;
            search.CornerRadius = new CornerRadius(15);
            search.Background = Theme.Card;
            search.BorderBrush = Theme.Stroke;
            search.BorderThickness = new Thickness(1);
            search.Cursor = Cursors.IBeam;
            Grid inside = new Grid();
            inside.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(32) });
            inside.ColumnDefinitions.Add(new ColumnDefinition());
            inside.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            TextBlock glass = Ui.Icon("\uE721", 12, Theme.TextTertiary);
            glass.HorizontalAlignment = HorizontalAlignment.Center;
            inside.Children.Add(glass);
            TextBlock prompt = Ui.Text("Search commands", Theme.TextSize, Theme.TextTertiary);
            prompt.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(prompt, 1);
            inside.Children.Add(prompt);
            Border keys = Ui.Chip("Ctrl+K", Theme.TextTertiary, Theme.CardRaised);
            keys.Margin = new Thickness(0, 0, 8, 0);
            keys.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(keys, 2);
            inside.Children.Add(keys);
            search.Child = inside;
            search.MouseLeftButtonUp += (object sender, MouseButtonEventArgs e) => palette.Show();
            WindowChrome.SetIsHitTestVisibleInChrome(search, true);
            Grid.SetColumn(search, 4);
            bar.Children.Add(search);
            return bar;
        }

        // The options bar: what the render is told to do at the left, the hint of the tool in the middle, the workspace at the right
        private Border BuildOptionsBar()
        {
            Border border = new Border();
            border.Background = Theme.WithAlpha(Theme.PanelColor, 200);
            border.BorderBrush = Theme.Stroke;
            border.BorderThickness = new Thickness(0, 0, 0, 1);
            Grid grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            StackPanel left = Ui.Horizontal();
            left.Margin = new Thickness(10, 0, 0, 0);
            left.VerticalAlignment = VerticalAlignment.Center;
            pauseButton = new FluentButton("\uE768", "Render", ButtonStyle.Accent);
            pauseButton.Click += (object sender, EventArgs e) => PauseOrRender();
            stopButton = new FluentButton("\uE71A", "Stop", ButtonStyle.Standard);
            stopButton.Margin = new Thickness(6, 0, 0, 0);
            stopButton.Click += (object sender, EventArgs e) => { if (Document != null) { Document.Stop(); } };
            restartButton = new FluentButton("\uE72C", "Restart", ButtonStyle.Standard);
            restartButton.Margin = new Thickness(6, 0, 0, 0);
            restartButton.Click += (object sender, EventArgs e) => Restart();
            threadsStepper = new Stepper(1, 256, Math.Max(1, Environment.ProcessorCount));
            threadsStepper.Width = 110;
            threadsStepper.Margin = new Thickness(14, 0, 0, 0);
            threadsStepper.ValueChanged += (object sender, EventArgs e) => { if (Document != null) { Document.SetThreads(threadsStepper.Value); } };
            threadsStepper.ToolTip = "Threads";
            haltBox = new Border();
            haltBox.Height = 32;
            haltBox.Margin = new Thickness(8, 0, 0, 0);
            haltBox.CornerRadius = new CornerRadius(Theme.ControlRadius);
            haltBox.Background = Theme.CardRaised;
            haltBox.BorderBrush = Theme.Stroke;
            haltBox.BorderThickness = new Thickness(1);
            haltBox.Cursor = Cursors.Hand;
            haltText = Ui.Text("Halt at ∞ (until stopped)", Theme.TextSize, Theme.Text);
            haltText.VerticalAlignment = VerticalAlignment.Center;
            haltText.Margin = new Thickness(12, 0, 12, 0);
            haltBox.Child = haltText;
            haltBox.MouseLeftButtonUp += (object sender, MouseButtonEventArgs e) => HaltMenu();
            left.Children.Add(pauseButton);
            left.Children.Add(stopButton);
            left.Children.Add(restartButton);
            left.Children.Add(threadsStepper);
            left.Children.Add(haltBox);
            grid.Children.Add(left);
            toolHint = Ui.Text("", Theme.TextSize, Theme.TextTertiary);
            toolHint.VerticalAlignment = VerticalAlignment.Center;
            toolHint.Margin = new Thickness(20, 0, 12, 0);
            toolHint.TextTrimming = TextTrimming.CharacterEllipsis;
            Grid.SetColumn(toolHint, 1);
            grid.Children.Add(toolHint);
            StackPanel right = Ui.Horizontal();
            right.VerticalAlignment = VerticalAlignment.Center;
            right.Margin = new Thickness(0, 0, 12, 0);
            TextBlock workspaceLabel = Ui.Text("Workspace", Theme.SmallSize, Theme.TextTertiary);
            workspaceLabel.VerticalAlignment = VerticalAlignment.Center;
            workspaceLabel.Margin = new Thickness(0, 0, 8, 0);
            workspaceBox = new Dropdown(WorkspaceNames, 0);
            workspaceBox.Width = 150;
            workspaceBox.ToolTip = "Render, Light mix, Compare, Mask, Scene, Queue or Farm";
            workspaceBox.SelectionChanged += (object sender, EventArgs e) => OpenWorkspace(workspaceBox.SelectedIndex);
            right.Children.Add(workspaceLabel);
            right.Children.Add(workspaceBox);
            Grid.SetColumn(right, 2);
            grid.Children.Add(right);
            border.Child = grid;
            return border;
        }

        private static readonly string[] WorkspaceNames = new string[] { "Render", "Light mix", "Compare", "Mask", "Scene", "Queue", "Farm" };

        // The workspace that the list asks for: the first four are the modes of the render page, the others pages of their own
        private void OpenWorkspace(int index)
        {
            if (index < 0)
            {
                return;
            }
            if (index < 4)
            {
                Mode = (WorkMode)index;
                Page = RailPage.Setup;
            }
            else
            {
                Page = index == 4 ? RailPage.Scene : (index == 5 ? RailPage.Queue : RailPage.Farm);
            }
            ShowPage();
        }

        // The tools, one under the other at the left edge, with the letter that chooses each
        private Border BuildToolBar()
        {
            Border bar = new Border();
            bar.Background = Theme.WithAlpha(Theme.PanelColor, 230);
            bar.BorderBrush = Theme.Stroke;
            bar.BorderThickness = new Thickness(0, 0, 1, 0);
            bar.Width = 48;
            StackPanel column = new StackPanel();
            column.Margin = new Thickness(5, 8, 5, 0);
            AddTool(column, "\uE7C9", "Hand (H): move the image. The middle button moves it with every tool.", ViewTool.Pan);
            AddTool(column, "\uE81D", "Probe (I): read the values of a pixel", ViewTool.Probe);
            AddTool(column, "\uE7C8", "Region (M): choose a part of the image to render", ViewTool.Region);
            AddTool(column, "\uE790", "Wand (W): select the pixels that are like the one clicked", ViewTool.Wand);
            AddTool(column, "\uE76D", "Brush (B): paint where the render should spend more samples", ViewTool.Brush);
            bar.Child = column;
            return bar;
        }

        private void AddTool(StackPanel column, string icon, string tip, ViewTool tool)
        {
            FluentButton button = new FluentButton(icon, null, ButtonStyle.Quiet, 38);
            button.Margin = new Thickness(0, 1, 0, 1);
            button.ToolTip = tip;
            button.Click += (object sender, EventArgs e) => ChooseTool(tool);
            toolButtons.Add(button);
            toolOrder.Add(tool);
            column.Children.Add(button);
        }

        private void ChooseTool(ViewTool tool)
        {
            if (currentView == null || !currentView.HasTools)
            {
                return;
            }
            int index = toolOrder.IndexOf(tool);
            if (index >= 0 && !toolButtons[index].Enabled)
            {
                return;
            }
            currentView.UseTool(tool);
            RefreshTools();
        }

        // Which tool is chosen, which can be used (the wand and the brush work on the importance of a noise aware render), and what the tool does
        public void RefreshTools()
        {
            bool show = currentView != null && currentView.HasTools;
            toolBar.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
            if (!show)
            {
                toolHint.Text = "";
                return;
            }
            Viewport surface = currentView.ActiveViewport;
            bool noiseAware = Document != null && Document.Tab != null && Document.Tab.NoiseAware;
            for (int i = 0; i < toolButtons.Count; ++i)
            {
                bool needsNoise = toolOrder[i] == ViewTool.Wand || toolOrder[i] == ViewTool.Brush;
                toolButtons[i].Enabled = !needsNoise || noiseAware;
                toolButtons[i].Selected = surface != null && surface.Tool == toolOrder[i];
            }
            string tool = surface == null ? "" : ToolHint(surface.Tool);
            if (!noiseAware && surface != null && (surface.Tool == ViewTool.Wand || surface.Tool == ViewTool.Brush))
            {
                tool = "The wand and the brush need an mlt or jrlt render with noise aware passes (Render setup, Chains)";
            }
            toolHint.Text = tool;
        }

        private static string ToolHint(ViewTool tool)
        {
            switch (tool)
            {
            case ViewTool.Pan:
                return "Hand: drag to move the image, wheel to zoom";
            case ViewTool.Probe:
                return "Probe: click or drag on the image to read a pixel";
            case ViewTool.Region:
                return "Region: drag a rectangle, then choose Render region";
            case ViewTool.Wand:
                return "Wand: click to select the pixels that are like the one clicked";
            case ViewTool.Brush:
                return "Brush: paint where the render should spend more samples";
            default:
                return "";
            }
        }

        public Viewport ActiveViewport
        {
            get { return currentView != null ? currentView.ActiveViewport : null; }
        }

        // The menus
        private List<MenuEntry> MenuFile()
        {
            List<MenuEntry> entries = new List<MenuEntry>();
            entries.Add(MenuEntry.Item("Open scene...", "Ctrl+O", OpenDialog, null, null));
            entries.Add(MenuEntry.Item("Save image as PNG...", "Ctrl+S", SaveImage, null, () => Pipeline.Bitmap != null));
            entries.Add(MenuEntry.Item("Close render", "Ctrl+W", () => { if (Document != null) { CloseDocument(Document); } }, null, () => Document != null));
            entries.Add(MenuEntry.Line());
            entries.Add(MenuEntry.Item("Settings", null, () => SetPage(RailPage.Settings), null, null));
            entries.Add(MenuEntry.Item("Exit", "Alt+F4", Close, null, null));
            return entries;
        }

        private List<MenuEntry> MenuView()
        {
            List<MenuEntry> entries = new List<MenuEntry>();
            Func<bool> hasViewport = () => ActiveViewport != null;
            entries.Add(MenuEntry.Item("Zoom in", "Ctrl+=", () => ActiveViewport.ZoomIn(), null, hasViewport));
            entries.Add(MenuEntry.Item("Zoom out", "Ctrl+-", () => ActiveViewport.ZoomOut(), null, hasViewport));
            entries.Add(MenuEntry.Item("Fit on screen", "Ctrl+0", () => ActiveViewport.Fit(), null, hasViewport));
            entries.Add(MenuEntry.Item("Actual pixels (100%)", "Ctrl+1", () => ActiveViewport.SetZoomPercent(100), null, hasViewport));
            entries.Add(MenuEntry.Line());
            entries.Add(MenuEntry.Item("Brighter by half a stop", null, () => { Pipeline.ExposureStops += 0.5; RefreshImage(); }, null, null));
            entries.Add(MenuEntry.Item("Darker by half a stop", null, () => { Pipeline.ExposureStops -= 0.5; RefreshImage(); }, null, null));
            entries.Add(MenuEntry.Item("Reset the exposure", null, () => { Pipeline.ExposureStops = 0; RefreshImage(); }, null, null));
            return entries;
        }

        private List<MenuEntry> MenuRender()
        {
            List<MenuEntry> entries = new List<MenuEntry>();
            entries.Add(MenuEntry.Item("Render, pause or resume", "Space", PauseOrRender, null, null));
            entries.Add(MenuEntry.Item("Stop", null, () => Document.Stop(), null, () => Document != null && (Document.IsActive || Document.State == JobState.Queued)));
            entries.Add(MenuEntry.Item("Restart", "Ctrl+R", Restart, null, () => Document != null));
            entries.Add(MenuEntry.Line());
            entries.Add(MenuEntry.Item("Polarisation", null, () => ToggleSetup(delegate (RenderSetup s) { s.Polarised = !s.Polarised; }), () => Document != null && Document.Setup.Polarised, () => Document != null));
            return entries;
        }

        private List<MenuEntry> MenuWindow()
        {
            List<MenuEntry> entries = new List<MenuEntry>();
            PaneLayout panes = currentView != null ? currentView.Panes : null;
            PaneEdge[] edges = new PaneEdge[] { PaneEdge.Left, PaneEdge.Right, PaneEdge.Bottom };
            foreach (PaneEdge edge in edges)
            {
                PaneEdge captured = edge;
                bool has = panes != null && panes.Has(edge);
                string title = has ? panes.TitleOf(edge) : (edge == PaneEdge.Left ? "Left pane" : (edge == PaneEdge.Right ? "Right pane" : "Dock"));
                entries.Add(MenuEntry.Item(title, PaneLayout.KeysOf(edge), () => panes.Toggle(captured), () => has && panes.IsOpen(captured), () => has));
            }
            entries.Add(MenuEntry.Item("Hide or show all panels", "Tab", () => panes.ToggleAll(), null, () => panes != null));
            entries.Add(MenuEntry.Item("Reset the layout", null, ResetLayout, null, () => panes != null));
            entries.Add(MenuEntry.Line());
            string[] tabs = new string[] { "Console", "Statistics", "Farm", "Scene info" };
            for (int i = 0; i < tabs.Length; ++i)
            {
                int index = i;
                entries.Add(MenuEntry.Item(tabs[i], null, () => ShowDockTab(index), null, null));
            }
            entries.Add(MenuEntry.Line());
            for (int i = 0; i < WorkspaceNames.Length; ++i)
            {
                int index = i;
                entries.Add(MenuEntry.Item(WorkspaceNames[i], null, () => OpenWorkspace(index), () => workspaceBox.SelectedIndex == index, null));
            }
            return entries;
        }

        private List<MenuEntry> MenuHelp()
        {
            List<MenuEntry> entries = new List<MenuEntry>();
            entries.Add(MenuEntry.Item("Search commands", "Ctrl+K", palette.Show, null, null));
            entries.Add(MenuEntry.Item("Keys", null, () => SetPage(RailPage.Settings), null, null));
            return entries;
        }

        // The panes of the page that is shown
        private void ResetLayout()
        {
            if (currentView != null && currentView.Panes != null)
            {
                currentView.Panes.Reset();
                Viewport surface = currentView.ActiveViewport;
                if (surface != null)
                {
                    surface.Fit();
                }
            }
        }

        private void ShowDockTab(int index)
        {
            SetMode(WorkMode.Render);
            RenderView render = View("render") as RenderView;
            if (render != null)
            {
                render.ShowDockTab(index);
            }
        }

        // Window: pages
        private void ShowPage()
        {
            string key;
            switch (Page)
            {
            case RailPage.Scene:
                key = "scene";
                break;
            case RailPage.Queue:
                key = "queue";
                break;
            case RailPage.Farm:
                key = "farm";
                break;
            case RailPage.Settings:
                key = "settings";
                break;
            default:
                key = Mode == WorkMode.LightMix ? "lightmix" : (Mode == WorkMode.Compare ? "compare" : (Mode == WorkMode.Mask ? "mask" : "render"));
                break;
            }
            currentView = View(key);
            pageHost.Child = currentView;
            SyncWorkspace();
            if (Page == RailPage.Console)
            {
                RenderView render = currentView as RenderView;
                if (render != null)
                {
                    render.ShowConsole();
                }
            }
            currentView.Shown();
            currentView.DocumentChanged();
            RefreshImage();
            RefreshTools();
            status.Refresh(Document, Pipeline);
            status.RefreshView(ActiveViewport);
        }

        // The list of workspaces shows the page that is shown (the settings are no workspace)
        private void SyncWorkspace()
        {
            int index = Page == RailPage.Scene ? 4 : (Page == RailPage.Queue ? 5 : (Page == RailPage.Farm ? 6 : (int)Mode));
            workspaceBox.SelectedIndex = Page == RailPage.Settings ? -1 : index;
        }

        private void RebuildTabs()
        {
            tabStrip.Children.Clear();
            foreach (RenderDocument document in Workspace.Documents)
            {
                RenderDocument captured = document;
                tabStrip.Children.Add(MakeTab(document, document == Document));
            }
            FluentButton add = new FluentButton("", null, ButtonStyle.Quiet, 30);
            add.Margin = new Thickness(4, 0, 0, 4);
            add.VerticalAlignment = VerticalAlignment.Bottom;
            add.Click += (object sender, EventArgs e) => OpenDialog();
            tabStrip.Children.Add(add);
        }

        private Border MakeTab(RenderDocument document, bool active)
        {
            Border tab = new Border();
            tab.Width = 176;
            tab.Height = 34;
            tab.Margin = new Thickness(0, 0, 4, 0);
            tab.CornerRadius = new CornerRadius(8, 8, 0, 0);
            tab.Background = active ? Theme.Background : Theme.Transparent;
            tab.BorderBrush = Theme.Stroke;
            tab.BorderThickness = active ? new Thickness(1, 1, 1, 0) : new Thickness(0);
            tab.Cursor = Cursors.Hand;
            Grid grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(30) });
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28) });
            Brush ring = document.State == JobState.Running ? Theme.Accent : (document.State == JobState.Paused ? Theme.Warning : (document.State == JobState.Failed ? Theme.Danger : (document.State == JobState.Done || document.State == JobState.Stopped ? Theme.Ok : Theme.TextTertiary)));
            System.Windows.Shapes.Ellipse state = new System.Windows.Shapes.Ellipse();
            state.Width = 12;
            state.Height = 12;
            state.Stroke = ring;
            state.StrokeThickness = 2;
            state.HorizontalAlignment = HorizontalAlignment.Center;
            state.VerticalAlignment = VerticalAlignment.Center;
            if (document.State == JobState.Done)
            {
                state.Fill = ring;
            }
            grid.Children.Add(state);
            StackPanel words = new StackPanel();
            words.VerticalAlignment = VerticalAlignment.Center;
            TextBlock name = Ui.Text(document.Name, Theme.TextSize, Theme.Text, FontWeights.SemiBold);
            name.TextTrimming = TextTrimming.CharacterEllipsis;
            TextBlock sub = Ui.Text(document.SubLine, 10, Theme.TextTertiary);
            sub.TextTrimming = TextTrimming.CharacterEllipsis;
            words.Children.Add(name);
            words.Children.Add(sub);
            Grid.SetColumn(words, 1);
            grid.Children.Add(words);
            FluentButton close = new FluentButton("", null, ButtonStyle.Quiet, 24);
            close.Click += (object sender, EventArgs e) => CloseDocument(document);
            Grid.SetColumn(close, 2);
            grid.Children.Add(close);
            tab.Child = grid;
            tab.MouseLeftButtonUp += (object sender, MouseButtonEventArgs e) => { if (!close.IsMouseOver) { Activate(document); } };
            tab.MouseDown += (object sender, MouseButtonEventArgs e) => { if (e.ChangedButton == MouseButton.Middle) { CloseDocument(document); } };
            return tab;
        }

        private void CloseDocument(RenderDocument document)
        {
            bool active = document == Document;
            Workspace.Close(document);
            RebuildTabs();
            RefreshCommands();
            if (active)
            {
                Pipeline.Bitmap = null;
                NotifyDocument();
                RefreshImage();
            }
        }

        private void RefreshCommands()
        {
            RenderDocument document = Document;
            bool has = document != null;
            if (pauseButton == null)
            {
                return;
            }
            if (!has)
            {
                pauseButton.Icon = "";
                pauseButton.Label = "Render";
            }
            else if (document.State == JobState.Running)
            {
                pauseButton.Icon = "";
                pauseButton.Label = "Pause";
            }
            else if (document.State == JobState.Paused)
            {
                pauseButton.Icon = "";
                pauseButton.Label = "Resume";
            }
            else
            {
                pauseButton.Icon = "";
                pauseButton.Label = document.State == JobState.Queued ? "Queued" : "Render";
            }
            pauseButton.Enabled = !has || document.State != JobState.Queued;
            stopButton.Enabled = has && (document.IsActive || document.State == JobState.Queued);
            restartButton.Enabled = has;
            threadsStepper.Value = has ? document.Threads : threadsStepper.Value;
            haltText.Text = has ? document.HaltWords : "Halt at ∞ (until stopped)";
            Title = has ? document.Name + " - Magiview 2" : "Magiview 2";
        }

        private void PauseOrRender()
        {
            RenderDocument document = Document;
            if (document == null)
            {
                OpenDialog();
            }
            else if (document.State == JobState.Running)
            {
                document.Pause();
            }
            else if (document.State == JobState.Paused)
            {
                document.Resume();
            }
            else
            {
                StartRender();
            }
        }

        private void Restart()
        {
            RenderDocument document = Document;
            if (document == null)
            {
                return;
            }
            if (document.IsActive)
            {
                document.Stop();
                document.Cleanup();
                document.State = JobState.Idle;
            }
            StartRender();
        }

        private void HaltMenu()
        {
            RenderDocument document = Document;
            if (document == null)
            {
                return;
            }
            ContextMenu menu = new ContextMenu();
            menu.PlacementTarget = haltBox;
            menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
            AddHalt(menu, "Never (until stopped)", 0, 0);
            AddHalt(menu, "16 spp", 16, 0);
            AddHalt(menu, "64 spp", 64, 0);
            AddHalt(menu, "256 spp", 256, 0);
            AddHalt(menu, "1024 spp", 1024, 0);
            AddHalt(menu, "1 minute", 0, 60);
            AddHalt(menu, "5 minutes", 0, 300);
            AddHalt(menu, "30 minutes", 0, 1800);
            menu.IsOpen = true;
        }

        private void AddHalt(ContextMenu menu, string title, double spp, double seconds)
        {
            MenuItem item = new MenuItem();
            item.Header = title;
            item.Click += (object sender, RoutedEventArgs e) =>
            {
                Document.HaltSpp = spp;
                Document.HaltSeconds = seconds;
                RefreshCommands();
            };
            menu.Items.Add(item);
        }

        private void OnTimer(object sender, EventArgs e)
        {
            ++tickCount;
            try
            {
                bool changed = Workspace.Tick();
                if (changed)
                {
                    RefreshImage();
                }
                if (currentView != null)
                {
                    currentView.Tick();
                }
                if (tickCount % 5 == 0)
                {
                    RebuildTabs();
                    RefreshCommands();
                }
                status.Refresh(Document, Pipeline);
                status.RefreshView(ActiveViewport);
                if (tickCount % 5 == 0)
                {
                    RefreshTools();
                }
            }
            catch (Exception exception)
            {
                App.Report(exception);
            }
        }

        private void ApplyBackdrop()
        {
            try
            {
                controls.WindowBackdropHelper.SetBackdrop(this, controls.BackdropType.MainWindow, Theme.Dark);
                controls.WindowBackdropHelper.SetCornerPreference(this, controls.WindowCornerPreference.Round);
            }
            catch (Exception exception)
            {
                App.Report(exception);
                Background = Theme.Background;
            }
        }

        // The system theme changed: the brushes are new, so the pages are made again
        private void Rethemed()
        {
            views.Clear();
            root.Children.Clear();
            root.RowDefinitions.Clear();
            toolButtons.Clear();
            toolOrder.Clear();
            Build();
            ApplyBackdrop();
            ShowPage();
            RebuildTabs();
            RefreshCommands();
        }

        private void OnDropFile(object sender, DragEventArgs e)
        {
            string[] files = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (files != null)
            {
                foreach (string file in files)
                {
                    if (file.EndsWith(".pbrt", StringComparison.OrdinalIgnoreCase))
                    {
                        OpenScene(file);
                    }
                }
            }
        }

        private void OnClosing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            timer.Stop();
            Workspace.Shutdown();
        }

        private void OnPreviewKeyDown(object sender, KeyEventArgs e)
        {
            bool control = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
            bool alt = (Keyboard.Modifiers & ModifierKeys.Alt) != 0;
            bool typing = Keyboard.FocusedElement is TextBox;
            Key key = e.Key == Key.System ? e.SystemKey : e.Key;
            PaneLayout panes = currentView != null ? currentView.Panes : null;
            Viewport surface = ActiveViewport;
            if (control && key == Key.K)
            {
                palette.Show();
            }
            else if (control && key == Key.O)
            {
                OpenDialog();
            }
            else if (control && key == Key.S)
            {
                SaveImage();
            }
            else if (control && key == Key.R)
            {
                Restart();
            }
            else if (control && key == Key.W)
            {
                if (Document != null)
                {
                    CloseDocument(Document);
                }
            }
            else if (control && key == Key.B && panes != null)
            {
                panes.Toggle(alt ? PaneEdge.Right : PaneEdge.Left);
            }
            else if (control && key == Key.J && panes != null)
            {
                panes.Toggle(PaneEdge.Bottom);
            }
            else if (control && key == Key.D0 && surface != null)
            {
                surface.Fit();
            }
            else if (control && key == Key.D1 && surface != null)
            {
                surface.SetZoomPercent(100);
            }
            else if (control && (key == Key.OemPlus || key == Key.Add) && surface != null)
            {
                surface.ZoomIn();
            }
            else if (control && (key == Key.OemMinus || key == Key.Subtract) && surface != null)
            {
                surface.ZoomOut();
            }
            else if (!typing && !control && !alt && key == Key.Space)
            {
                PauseOrRender();
            }
            else if (!typing && !control && !alt && key == Key.Tab && panes != null)
            {
                panes.ToggleAll();
            }
            else if (!typing && !control && !alt && ToolOfKey(key).HasValue)
            {
                ChooseTool(ToolOfKey(key).Value);
            }
            else
            {
                return;
            }
            e.Handled = true;
        }

        // H, I, M, W and B choose the tools, as the letters in their tooltips say
        private static ViewTool? ToolOfKey(Key key)
        {
            switch (key)
            {
            case Key.H:
                return ViewTool.Pan;
            case Key.I:
                return ViewTool.Probe;
            case Key.M:
                return ViewTool.Region;
            case Key.W:
                return ViewTool.Wand;
            case Key.B:
                return ViewTool.Brush;
            default:
                return null;
            }
        }

        // The commands of the palette
        public List<KeyValuePair<string, Action>> Commands()
        {
            List<KeyValuePair<string, Action>> commands = new List<KeyValuePair<string, Action>>();
            commands.Add(Command("Open scene", OpenDialog));
            commands.Add(Command("Save image as PNG", SaveImage));
            commands.Add(Command("Render", StartRender));
            commands.Add(Command("Pause or resume", PauseOrRender));
            commands.Add(Command("Stop", () => { if (Document != null) { Document.Stop(); } }));
            commands.Add(Command("Restart", Restart));
            commands.Add(Command("Show Render", () => SetMode(WorkMode.Render)));
            commands.Add(Command("Show Light mix", () => SetMode(WorkMode.LightMix)));
            commands.Add(Command("Show Compare", () => SetMode(WorkMode.Compare)));
            commands.Add(Command("Show Mask", () => SetMode(WorkMode.Mask)));
            commands.Add(Command("Show Scene", () => SetPage(RailPage.Scene)));
            commands.Add(Command("Show Queue", () => SetPage(RailPage.Queue)));
            commands.Add(Command("Show Farm", () => SetPage(RailPage.Farm)));
            commands.Add(Command("Show Console", () => ShowDockTab(0)));
            commands.Add(Command("Settings", () => SetPage(RailPage.Settings)));
            commands.Add(Command("Fit image to window", () => { Viewport surface = ActiveViewport; if (surface != null) { surface.Fit(); } }));
            commands.Add(Command("Actual pixels (100%)", () => { Viewport surface = ActiveViewport; if (surface != null) { surface.SetZoomPercent(100); } }));
            commands.Add(Command("Show or hide the left pane", () => { if (currentView.Panes != null) { currentView.Panes.Toggle(PaneEdge.Left); } }));
            commands.Add(Command("Show or hide the right pane", () => { if (currentView.Panes != null) { currentView.Panes.Toggle(PaneEdge.Right); } }));
            commands.Add(Command("Show or hide the dock", () => { if (currentView.Panes != null) { currentView.Panes.Toggle(PaneEdge.Bottom); } }));
            commands.Add(Command("Hide or show all panels", () => { if (currentView.Panes != null) { currentView.Panes.ToggleAll(); } }));
            commands.Add(Command("Reset the layout", ResetLayout));
            commands.Add(Command("Technique: Footprint on or off", () => ToggleSetup(delegate (RenderSetup s) { s.Footprint = !s.Footprint; })));
            commands.Add(Command("Technique: Proxy tracing on or off", () => ToggleSetup(delegate (RenderSetup s) { s.ProxyTracing = !s.ProxyTracing; })));
            commands.Add(Command("Technique: Manifold sampling on or off", () => ToggleSetup(delegate (RenderSetup s) { s.Sms = !s.Sms; })));
            commands.Add(Command("Polarisation on or off", () => ToggleSetup(delegate (RenderSetup s) { s.Polarised = !s.Polarised; })));
            return commands;
        }

        private static KeyValuePair<string, Action> Command(string title, Action action)
        {
            return new KeyValuePair<string, Action>(title, action);
        }

        private void ToggleSetup(Action<RenderSetup> change)
        {
            if (Document != null)
            {
                change(Document.Setup);
                Document.Setup.Normalise();
                NotifyDocument();
            }
        }
    }
}
