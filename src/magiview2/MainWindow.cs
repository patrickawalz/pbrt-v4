// (not in pbrt-v4) magiview2/MainWindow.cs
//
// The window: the title bar with the tabs of the renders, the command bar, the rail of pages, the page, and the status bar. It owns the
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
        private readonly List<FluentButton> railButtons = new List<FluentButton>();
        private readonly DispatcherTimer timer = new DispatcherTimer();
        private FluentButton pauseButton;
        private FluentButton stopButton;
        private FluentButton restartButton;
        private Stepper threadsStepper;
        private Border haltBox;
        private TextBlock haltText;
        private Segmented modeSwitch;
        private StatusBar status;
        private CommandPalette palette;
        private ViewBase currentView;
        private int tickCount;
        private bool refreshing;

        public MainWindow()
        {
            Title = "Magiview 2";
            Width = 1680;
            Height = 1000;
            MinWidth = 1100;
            MinHeight = 700;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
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
            modeSwitch.SelectedIndex = (int)mode;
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
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(48) });
            root.RowDefinitions.Add(new RowDefinition());
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(28) });
            Grid title = BuildTitleBar();
            Grid.SetRow(title, 0);
            root.Children.Add(title);
            Border commands = BuildCommandBar();
            Grid.SetRow(commands, 1);
            root.Children.Add(commands);
            Grid body = new Grid();
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(48) });
            body.ColumnDefinitions.Add(new ColumnDefinition());
            StackPanel rail = BuildRail();
            body.Children.Add(rail);
            pageHost = new Border();
            pageHost.Background = Theme.Background;
            pageHost.CornerRadius = new CornerRadius(8, 0, 0, 0);
            pageHost.BorderBrush = Theme.Stroke;
            pageHost.BorderThickness = new Thickness(1, 1, 0, 0);
            Grid.SetColumn(pageHost, 1);
            body.Children.Add(pageHost);
            Grid.SetRow(body, 2);
            root.Children.Add(body);
            status = new StatusBar();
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
            TextBlock name = Ui.Text("Magiview 2", Theme.TextSize, Theme.Text, FontWeights.SemiBold);
            name.VerticalAlignment = VerticalAlignment.Center;
            name.Margin = new Thickness(0, 0, 18, 0);
            Grid.SetColumn(name, 1);
            bar.Children.Add(name);
            tabStrip = new StackPanel();
            tabStrip.Orientation = Orientation.Horizontal;
            tabStrip.VerticalAlignment = VerticalAlignment.Bottom;
            WindowChrome.SetIsHitTestVisibleInChrome(tabStrip, true);
            Grid.SetColumn(tabStrip, 2);
            bar.Children.Add(tabStrip);
            Border search = new Border();
            search.Width = 330;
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
            TextBlock glass = Ui.Icon("", 12, Theme.TextTertiary);
            glass.HorizontalAlignment = HorizontalAlignment.Center;
            inside.Children.Add(glass);
            TextBlock prompt = Ui.Text("Search commands and settings", Theme.TextSize, Theme.TextTertiary);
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

        private Border BuildCommandBar()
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
            FluentButton open = new FluentButton("", "Open", ButtonStyle.Quiet);
            open.Click += (object sender, EventArgs e) => OpenDialog();
            FluentButton save = new FluentButton("", "Save image", ButtonStyle.Quiet);
            save.Click += (object sender, EventArgs e) => SaveImage();
            pauseButton = new FluentButton("", "Render", ButtonStyle.Accent);
            pauseButton.Margin = new Thickness(12, 0, 0, 0);
            pauseButton.Click += (object sender, EventArgs e) => PauseOrRender();
            stopButton = new FluentButton("", "Stop", ButtonStyle.Standard);
            stopButton.Margin = new Thickness(6, 0, 0, 0);
            stopButton.Click += (object sender, EventArgs e) => { if (Document != null) { Document.Stop(); } };
            restartButton = new FluentButton("", "Restart", ButtonStyle.Standard);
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
            left.Children.Add(open);
            left.Children.Add(save);
            left.Children.Add(pauseButton);
            left.Children.Add(stopButton);
            left.Children.Add(restartButton);
            left.Children.Add(threadsStepper);
            left.Children.Add(haltBox);
            grid.Children.Add(left);
            StackPanel right = Ui.Horizontal();
            right.VerticalAlignment = VerticalAlignment.Center;
            right.Margin = new Thickness(0, 0, 12, 0);
            modeSwitch = new Segmented(new string[] { "Render", "Light mix", "Compare", "Mask" }, 0);
            modeSwitch.SelectionChanged += (object sender, EventArgs e) => { Mode = (WorkMode)modeSwitch.SelectedIndex; Page = RailPage.Setup; ShowPage(); };
            FluentButton reset = new FluentButton("", null, ButtonStyle.Quiet);
            reset.ToolTip = "Reset layout";
            reset.Margin = new Thickness(10, 0, 0, 0);
            reset.Click += (object sender, EventArgs e) => { RenderView render = View("render") as RenderView; if (render != null) { render.ResetLayout(); } };
            FluentButton settings = new FluentButton("", null, ButtonStyle.Quiet);
            settings.ToolTip = "Settings";
            settings.Click += (object sender, EventArgs e) => SetPage(RailPage.Settings);
            right.Children.Add(modeSwitch);
            right.Children.Add(reset);
            right.Children.Add(settings);
            Grid.SetColumn(right, 2);
            grid.Children.Add(right);
            border.Child = grid;
            return border;
        }

        private StackPanel BuildRail()
        {
            StackPanel rail = new StackPanel();
            rail.Background = Theme.Transparent;
            rail.Margin = new Thickness(0, 8, 0, 0);
            string[] icons = new string[] { "", "", "", "", "" };
            string[] names = new string[] { "Setup", "Scene", "Queue", "Farm", "Console" };
            for (int i = 0; i < names.Length; ++i)
            {
                RailPage page = (RailPage)i;
                FluentButton button = new FluentButton(i == 0 ? "" : icons[i], null, ButtonStyle.Quiet, 40);
                button.Margin = new Thickness(4, 2, 4, 2);
                button.ToolTip = names[i];
                button.Click += (object sender, EventArgs e) => SetPage(page);
                railButtons.Add(button);
                rail.Children.Add(button);
            }
            return rail;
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
            for (int i = 0; i < railButtons.Count; ++i)
            {
                railButtons[i].Selected = (int)Page == i;
            }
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
            status.Refresh(Document, Pipeline);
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
            tab.Width = 214;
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
                WindowBackdropHelper.SetBackdrop(this, BackdropType.MainWindow, Theme.Dark);
                WindowBackdropHelper.SetCornerPreference(this, WindowCornerPreference.Round);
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
            railButtons.Clear();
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
            if (control && e.Key == Key.K)
            {
                palette.Show();
                e.Handled = true;
            }
            else if (control && e.Key == Key.O)
            {
                OpenDialog();
                e.Handled = true;
            }
            else if (control && e.Key == Key.S)
            {
                SaveImage();
                e.Handled = true;
            }
            else if (e.Key == Key.Space && !(Keyboard.FocusedElement is TextBox))
            {
                PauseOrRender();
                e.Handled = true;
            }
            else if (control && e.Key == Key.D0)
            {
                RenderView render = View("render") as RenderView;
                if (render != null)
                {
                    render.Surface.Fit();
                }
                e.Handled = true;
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
            commands.Add(Command("Show Console", () => SetPage(RailPage.Console)));
            commands.Add(Command("Settings", () => SetPage(RailPage.Settings)));
            commands.Add(Command("Fit image to window", () => { RenderView render = View("render") as RenderView; if (render != null) { render.Surface.Fit(); } }));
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
