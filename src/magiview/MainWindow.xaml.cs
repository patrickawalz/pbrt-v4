// (not in pbrt-v4) magiview/MainWindow.xaml.cs
//
// A window on a progressive render. It holds a RenderSession (progressive.cs): the render runs on a thread of the window's, the
// session's film thread makes an image at the interval asked for, and the window shows it. The buttons are the session's
// Pause(), Resume(), Stop() and Threads. The window around the film is a DockSite (src/controls/DockSite.cs): the Channels, Light groups
// and Navigator panels dock at its sides, float, and tab together as those of Photoshop do, and the layout is kept between runs.
// A change to a light group asks the session for a new image, of a render that is running, paused or finished alike.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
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
            App.Log("window: components made");
            zoomBox.Items.Add("Fit");
            for (int i = 0; i < ZoomPanel.LevelCount; ++i)
            {
                zoomBox.Items.Add(ZoomText(ZoomPanel.Level(i)));
            }
            ShowZoom();
            zoomPanel.ZoomFactorChanged += OnZoomFactorChanged;
            App.Log("window: toolbar");
            imageToolbar = new ImageToolbar(zoomPanel);
            filmHost.Children.Add(imageToolbar);
            imageToolbar.Attach(filmHost);
            App.Log("window: panels");
            MakePanels();
            App.Log("window: panels made");
            // The renderer is started once for the life of the window
            PBRTOptions options = new PBRTOptions();
            options.quiet = true;
            pbrt.pbrt.InitPBRT(options);
            App.Log("window: renderer started");
            threadsText.Text = pbrt.pbrt.RunningThreads().ToString(CultureInfo.InvariantCulture);
            statusTimer = new DispatcherTimer();
            statusTimer.Interval = TimeSpan.FromMilliseconds(250);
            statusTimer.Tick += OnStatusTick;
            statusTimer.Start();
        }

        // MainWindow Private Methods
        private void OnOpen(object sender, RoutedEventArgs e)
        {
            OpenFileDialog dialog = new OpenFileDialog();
            dialog.Filter = "pbrt scenes (*.pbrt)|*.pbrt|All files (*.*)|*.*";
            if (dialog.ShowDialog(this) == true)
            {
                sceneFile = dialog.FileName;
                statusText.Text = "Scene:";
                fileText.Text = sceneFile;
                startButton.IsEnabled = session == null;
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
                Directory.SetCurrentDirectory(Path.GetDirectoryName(file));
                BasicScene scene = new BasicScene();
                BasicSceneBuilder builder = new BasicSceneBuilder(scene);
                pbrt.pbrt.ParseFiles(builder, new string[] { file });
                RenderSession.Next = started;
                pbrt.pbrt.RenderCPU(scene);
                Dispatcher.BeginInvoke(new Action(OnRenderEnded));
            });
            renderThread.IsBackground = true;
            renderThread.Name = "render";
            renderThread.Start();
            startButton.IsEnabled = false;
            openButton.IsEnabled = false;
            pauseButton.IsEnabled = true;
            pauseButton.Content = "Pause";
            stopButton.IsEnabled = true;
            fewerButton.IsEnabled = true;
            moreButton.IsEnabled = true;
            saveButton.IsEnabled = true;
        }

        private void OnRenderEnded()
        {
            // The session is kept: its film still makes images when a layer changes
            ended = session;
            session = null;
            startButton.IsEnabled = sceneFile != null;
            openButton.IsEnabled = true;
            pauseButton.IsEnabled = false;
            stopButton.IsEnabled = false;
            ShowImage(ended.LatestImage);
        }

        private void OnPause(object sender, RoutedEventArgs e)
        {
            if (session == null)
            {
                return;
            }
            if (session.IsPaused)
            {
                session.Resume();
                pauseButton.Content = "Pause";
            }
            else
            {
                session.Pause();
                pauseButton.Content = "Resume";
            }
        }

        private void OnStop(object sender, RoutedEventArgs e)
        {
            if (session != null)
            {
                // (the pass under way is finished first)
                session.Stop();
                stopButton.IsEnabled = false;
                pauseButton.IsEnabled = false;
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

        private void OnExposure(object sender, RoutedPropertyChangedEventArgs<double> e)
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
            RenderSession shown = session ?? ended;
            if (shown == null || shown.Film == null)
            {
                return;
            }
            string state = session == null ? "finished" : (session.IsPaused ? "paused" : "rendering");
            statusText.Text = string.Format(CultureInfo.InvariantCulture, "{0}   {1} passes   {2:F1} s   {3:F2} passes/s   image at {4:F2} spp",
                                            state, shown.Passes, shown.Elapsed, shown.Elapsed > 0 ? shown.Passes / shown.Elapsed : 0,
                                            shown.LatestImageSpp);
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
            layersPanel.LayerChosen += OnLayerChosen;
            channelsPanel = new ChannelsPanel();
            channelsPanel.SelectionChanged += OnChannelChosen;
            lightPanel = new LightGroupsPanel();
            lightPanel.Changed += OnLightGroupsChanged;
            navigator = new Navigator();
            navigator.Attach(zoomPanel);
            layersItem = new DockPanelItem("layers", "Layers", layersPanel);
            channelsItem = new DockPanelItem("channels", "Channels", channelsPanel);
            lightItem = new DockPanelItem("lightgroups", "Light groups", lightPanel);
            navigatorItem = new DockPanelItem("navigator", "Navigator", navigator);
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
            // (the panels are docked, or put back, in their places: Light groups at the left, Navigator over Channels at the right)
            foreach (DockPanelItem item in new DockPanelItem[] { lightItem, navigatorItem, layersItem, channelsItem })
            {
                if (dockSite.Items.Contains(item))
                {
                    dockSite.Close(item);
                }
            }
            dockSite.Add(lightItem, DockSide.Left, 0);
            dockSite.Add(navigatorItem, DockSide.Right, 0);
            dockSite.Add(layersItem, DockSide.Right, 1);
            dockSite.Add(channelsItem, DockSide.Right, 2);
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
            dockSite.Toggle(id == "layers" ? layersItem : id == "channels" ? channelsItem : id == "lightgroups" ? lightItem : navigatorItem);
        }

        private void OnWindowMenuOpened(object sender, RoutedEventArgs e)
        {
            layersMenu.IsChecked = dockSite.IsOpen(layersItem);
            channelsMenu.IsChecked = dockSite.IsOpen(channelsItem);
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

        // Another row of the Channels panel: the film shows that channel
        // Another layer: the Channels panel shows its channels, and the film its first
        private void OnLayerChosen(object sender, EventArgs e)
        {
            ChannelLayer layer = layersPanel.SelectedLayer;
            if (layer != null)
            {
                channelsPanel.SetGroups(layer.Groups);
            }
            OnChannelChosen(sender, e);
        }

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

        // The image in the window: the channel that the Channels panel has chosen at the exposure of the slider, and the small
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
            ChannelLayer active = layersPanel.SelectedLayer;
            if (active != null && !channelsPanel.Has(active.Groups))
            {
                channelsPanel.SetGroups(active.Groups);
            }
            lightPanel.SetLayers(layers);
            float exposure = (float)Math.Pow(2, exposureSlider.Value);
            ChannelGroup chosen = channelsPanel.SelectedGroup;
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
            ChannelModel.Map(values, width * height, chosen, channelsPanel.SelectedComponent, exposure, pixels, out low, out high);
            bitmap.WritePixels(new Int32Rect(0, 0, width, height), pixels, 4 * width, 0);
            if (chosen.Display == ChannelDisplay.Range || chosen.Display == ChannelDisplay.Signed)
            {
                channelsPanel.SetInfo(string.Format(CultureInfo.InvariantCulture, "{0}: black {1:G4}, white {2:G4}", chosen.Title, low, high));
            }
            else
            {
                channelsPanel.SetInfo(chosen.Title);
            }
            ShowThumbnails(image, groups, exposure);
            ShowLayerThumbnails(image, exposure);
        }

        // The small picture of each layer: its first group, whole
        private void ShowLayerThumbnails(pbrt.Image image, float exposure)
        {
            int step = Math.Max(1, image.Resolution().x / ThumbnailWidth);
            for (int i = 0; i < layersPanel.LayerCount; ++i)
            {
                ChannelGroup group = layersPanel.Layer(i).Groups[0];
                int width, height;
                float[] values = ChannelModel.Gather(image, group, step, out width, out height);
                byte[] small = new byte[4 * width * height];
                float low, high;
                ChannelModel.Map(values, width * height, group, -1, exposure, small, out low, out high);
                layersPanel.SetThumbnail(i, width, height, small);
            }
        }

        // The small picture of each row of the Channels panel and of each light group
        private void ShowThumbnails(pbrt.Image image, List<ChannelGroup> groups, float exposure)
        {
            int step = Math.Max(1, image.Resolution().x / ThumbnailWidth);
            ChannelGroup gathered = null;
            float[] values = null;
            int width = 0, height = 0;
            for (int row = 0; row < channelsPanel.RowCount; ++row)
            {
                ChannelGroup group = channelsPanel.RowGroup(row);
                if (group != gathered)
                {
                    values = ChannelModel.Gather(image, group, step, out width, out height);
                    gathered = group;
                }
                byte[] small = new byte[4 * width * height];
                float low, high;
                ChannelModel.Map(values, width * height, group, channelsPanel.RowComponent(row), exposure, small, out low, out high);
                channelsPanel.SetThumbnail(row, width, height, small);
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
                ChannelModel.Map(layerValues, width * height, match, -1, exposure, small, out low, out high);
                lightPanel.SetThumbnail(layer, width, height, small);
            }
        }

        // The zoom of the film

        private static string ZoomText(double factor)
        {
            return (100 * factor).ToString("0.##", CultureInfo.InvariantCulture) + "%";
        }

        // The zoom as the text of the box (a text that is one of the levels selects it: that is not a level being chosen)
        private void ShowZoom()
        {
            showingZoom = true;
            zoomBox.Text = ZoomText(zoomPanel.ZoomFactor);
            showingZoom = false;
        }

        private void OnZoomFactorChanged(object sender, EventArgs e)
        {
            ShowZoom();
        }

        // A zoom level chosen from the list
        private void OnZoomChosen(object sender, SelectionChangedEventArgs e)
        {
            if (showingZoom || e.AddedItems.Count == 0)
            {
                return;
            }
            string chosen = (string)e.AddedItems[0];
            if (chosen == "Fit")
            {
                zoomPanel.ZoomToFit();
            }
            else
            {
                zoomPanel.ZoomTo(double.Parse(chosen.TrimEnd('%'), CultureInfo.InvariantCulture) / 100);
            }
            ShowZoom();
        }

        private void OnZoomOut(object sender, RoutedEventArgs e)
        {
            zoomPanel.ZoomOut();
        }

        private void OnZoomIn(object sender, RoutedEventArgs e)
        {
            zoomPanel.ZoomIn();
        }

        private void OnZoomFit(object sender, RoutedEventArgs e)
        {
            zoomPanel.ZoomToFit();
        }

        private void OnZoomActual(object sender, RoutedEventArgs e)
        {
            zoomPanel.Zoom100Percent();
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
        private Thread renderThread;
        private WriteableBitmap bitmap;
        private bool showingZoom;
        private byte[] pixels;
        private int showing;
        private const int ThumbnailWidth = 96;
        private LayersPanel layersPanel;
        private ChannelsPanel channelsPanel;
        private LightGroupsPanel lightPanel;
        private Navigator navigator;
        private DockPanelItem layersItem, channelsItem, lightItem, navigatorItem;
        private readonly DispatcherTimer statusTimer;
    }
}
