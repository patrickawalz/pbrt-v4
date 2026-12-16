// (not in pbrt-v4) magiview2/RenderView.cs
//
// The Render page: the viewport in the middle with the setup pane at its left, the panels at its right and the dock under it (each of them can
// be hidden, see PaneLayout). Over the viewport there are only the channel to show, the readout of the probe and, when a region is chosen,
// its buttons; the tools are the toolbar of the window and the zoom and exposure are in the status bar.

using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using magiview;

namespace magiview2
{
    // RenderView Definition
    public sealed class RenderView : ViewBase
    {
        public readonly Viewport Surface = new Viewport();

        private readonly SetupPane setup;
        private readonly RightPane right;
        private readonly Dock dock;
        private readonly Border probeHud = new Border();
        private readonly TextBlock probeText = Ui.Text("", Theme.SmallSize, Theme.TextSecondary);
        private readonly Border regionBar = new Border();
        private readonly Border channelHost = new Border();
        private readonly List<ChannelGroup> channelGroups = new List<ChannelGroup>();
        private Dropdown channelBox;
        private RenderDocument attached;
        private JobState lastState = JobState.Idle;
        private string channelKey = "";
        private int tickCount;

        public RenderView(MainWindow owner) : base(owner)
        {
            setup = new SetupPane(owner);
            right = new RightPane(owner, Surface);
            dock = new Dock(owner);
            Grid viewportGrid = new Grid();
            viewportGrid.Children.Add(Surface);
            BuildOverlays(viewportGrid);
            Panes = new PaneLayout("render");
            Panes.Set(PaneEdge.Left, setup, "Render setup", 316, true, 240, 560, false, null);
            Panes.Set(PaneEdge.Right, right, "Panels", 328, true, 240, 560, false, null);
            Panes.Set(PaneEdge.Bottom, dock, "Dock", 200, false, 110, 640, true, DockStrip());
            Panes.Centre = viewportGrid;
            Children.Add(Panes);
            dock.HideRequested += (object sender, EventArgs e) => Panes.SetOpen(PaneEdge.Bottom, false);
            Surface.ProbeMoved += (object sender, Point point) =>
            {
                ProbeValues values = ImagePipeline.Probe(Owner.Document, (int)Math.Floor(point.X), (int)Math.Floor(point.Y));
                right.ShowProbe(values);
                ShowProbeHud(values);
            };
            Surface.RegionChosen += (object sender, Rect region) => { regionBar.Visibility = Visibility.Visible; };
        }

        public override Viewport ActiveViewport
        {
            get { return Surface; }
        }

        public override bool HasTools
        {
            get { return true; }
        }

        public override void UseTool(ViewTool tool)
        {
            if (tool == ViewTool.Wand || tool == ViewTool.Brush)
            {
                Owner.SetMode(WorkMode.Mask);
                MaskView mask = Owner.View("mask") as MaskView;
                if (mask != null)
                {
                    mask.UseTool(tool);
                }
                return;
            }
            base.UseTool(tool);
        }

        public void ResetLayout()
        {
            Panes.Reset();
            Surface.Fit();
        }

        public void ShowConsole()
        {
            Panes.SetOpen(PaneEdge.Bottom, true);
            dock.ShowConsole();
        }

        public void ShowDockTab(int index)
        {
            Panes.SetOpen(PaneEdge.Bottom, true);
            dock.SelectTab(index);
        }

        public override void Shown()
        {
            Surface.Fit();
        }

        public override void DocumentChanged()
        {
            RenderDocument document = Owner.Document;
            bool different = document != attached;
            attached = document;
            if (different)
            {
                setup.Attach(document);
                Surface.Picture = null;
                Surface.ProbePoint = null;
                Surface.Region = null;
                regionBar.Visibility = Visibility.Collapsed;
                right.ShowProbe(null);
            }
            else if (document != null && document.State != lastState)
            {
                setup.Rebuild();
            }
            lastState = document == null ? JobState.Idle : document.State;
            Surface.Rendering = document != null && document.State == JobState.Running;
            Surface.Chip = document == null ? "" : document.Setup.Summary() + " · seed " + document.Seed;
            Owner.RefreshTools();
            Surface.Refresh();
        }

        public override void ImageChanged()
        {
            ImagePipeline pipeline = Owner.Pipeline;
            if (pipeline.Bitmap != null)
            {
                Surface.SetPicture(pipeline.Bitmap);
            }
            RebuildChannels();
            right.Refresh();
            dock.Refresh();
            Surface.Refresh();
        }

        public override void Tick()
        {
            ++tickCount;
            if (tickCount % 5 == 0)
            {
                dock.Refresh();
            }
        }

        // What the strip of the hidden dock shows: the names of its tabs, each of which shows the dock at that tab
        private UIElement DockStrip()
        {
            StackPanel row = Ui.Horizontal();
            string[] names = new string[] { "Console", "Statistics", "Farm", "Scene info" };
            for (int i = 0; i < names.Length; ++i)
            {
                int index = i;
                TextBlock label = Ui.Text(names[i], Theme.SmallSize, Theme.TextSecondary, FontWeights.SemiBold);
                label.VerticalAlignment = VerticalAlignment.Center;
                label.Margin = new Thickness(6, 0, 10, 0);
                label.MouseLeftButtonUp += (object sender, System.Windows.Input.MouseButtonEventArgs e) => dock.SelectTab(index);
                row.Children.Add(label);
            }
            return row;
        }

        private void BuildOverlays(Grid host)
        {
            // The channel that is shown, at the top right
            channelHost.HorizontalAlignment = HorizontalAlignment.Right;
            channelHost.VerticalAlignment = VerticalAlignment.Top;
            channelHost.Margin = new Thickness(0, 10, 10, 0);
            channelHost.Visibility = Visibility.Collapsed;
            host.Children.Add(channelHost);
            // The probe readout, at the bottom left
            probeHud.HorizontalAlignment = HorizontalAlignment.Left;
            probeHud.VerticalAlignment = VerticalAlignment.Bottom;
            probeHud.Margin = new Thickness(Viewport.RulerSize + 10, 0, 0, 10);
            probeHud.Background = Theme.WithAlpha(Theme.PanelColor, 235);
            probeHud.BorderBrush = Theme.Stroke;
            probeHud.BorderThickness = new Thickness(1);
            probeHud.CornerRadius = new CornerRadius(8);
            probeHud.Padding = new Thickness(10, 6, 10, 6);
            probeHud.Visibility = Visibility.Collapsed;
            probeText.FontFamily = Theme.Mono;
            probeHud.Child = probeText;
            host.Children.Add(probeHud);
            // The region that is chosen
            regionBar.HorizontalAlignment = HorizontalAlignment.Center;
            regionBar.VerticalAlignment = VerticalAlignment.Top;
            regionBar.Margin = new Thickness(0, 10, 0, 0);
            regionBar.Background = Theme.WithAlpha(Theme.PanelColor, 240);
            regionBar.BorderBrush = Theme.Stroke;
            regionBar.BorderThickness = new Thickness(1);
            regionBar.CornerRadius = new CornerRadius(8);
            regionBar.Padding = new Thickness(6);
            regionBar.Visibility = Visibility.Collapsed;
            StackPanel regionRow = Ui.Horizontal();
            FluentButton renderRegion = new FluentButton("\uE768", "Render region", ButtonStyle.Accent, 30);
            renderRegion.Click += (object sender, EventArgs e) => RenderRegion();
            FluentButton whole = new FluentButton("\uE894", "Whole image", ButtonStyle.Standard, 30);
            whole.Margin = new Thickness(6, 0, 0, 0);
            whole.Click += (object sender, EventArgs e) => WholeImage();
            regionRow.Children.Add(renderRegion);
            regionRow.Children.Add(whole);
            regionBar.Child = regionRow;
            host.Children.Add(regionBar);
        }

        // The channels that can be shown are one list under one name (the layers panel has the same, in more words)
        private void RebuildChannels()
        {
            ImagePipeline pipeline = Owner.Pipeline;
            string key = pipeline.ShownGroup;
            foreach (ChannelGroup group in pipeline.Groups)
            {
                key += "," + group.Name;
            }
            if (key == channelKey)
            {
                return;
            }
            channelKey = key;
            channelGroups.Clear();
            List<string> titles = new List<string>();
            int selected = 0;
            foreach (ChannelGroup group in pipeline.Groups)
            {
                if (group.IsLightGroup || ChannelModel.IsImportance(group) || (ChannelModel.IsPolarisation(group) && group.Name != "dolp" && group.Name != "aolp" && group.Name != "stokes.S0"))
                {
                    continue;
                }
                if (pipeline.ShownGroup == group.Name)
                {
                    selected = channelGroups.Count;
                }
                channelGroups.Add(group);
                titles.Add(group.IsComposite ? "Beauty" : (group.Name == "dolp" ? "DoP" : (group.Name == "stokes.S0" ? "Stokes" : group.Title)));
            }
            channelHost.Visibility = titles.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
            channelBox = new Dropdown(titles, selected);
            channelBox.Width = 150;
            channelBox.ToolTip = "The channel that is shown";
            channelBox.SelectionChanged += (object sender, EventArgs e) =>
            {
                pipeline.ShownGroup = channelGroups[channelBox.SelectedIndex].Name;
                pipeline.ShownComponent = -1;
                Owner.RefreshImage();
            };
            channelHost.Child = channelBox;
        }

        private void ShowProbeHud(ProbeValues values)
        {
            if (values == null)
            {
                probeHud.Visibility = Visibility.Collapsed;
                return;
            }
            probeHud.Visibility = Visibility.Visible;
            string text = "(" + values.X + ", " + values.Y + ")  RGB " + Ui.Number(values.R, "G4") + "  " + Ui.Number(values.G, "G4") + "  " + Ui.Number(values.B, "G4");
            if (values.HasStokes)
            {
                text += "\nS0 " + Ui.Number(values.S0, "G4") + "  S1 " + Ui.Number(values.S1, "G4") + "  S2 " + Ui.Number(values.S2, "G4") + "  S3 " + Ui.Number(values.S3, "G4")
                    + "\nDoP " + Ui.Number(values.Dop * 100, "F1") + " %  AoLP " + Ui.Number(values.Aolp, "F1") + "°";
            }
            text += "\n" + Ui.Number(values.Spp, "F0") + " spp";
            probeText.Text = text;
        }

        private void RenderRegion()
        {
            RenderDocument document = Owner.Document;
            if (document == null || !Surface.Region.HasValue || Surface.PictureWidth == 0)
            {
                return;
            }
            Rect region = Surface.Region.Value;
            // (the window is given over the whole image: the picture is a part of it where a window is set already)
            double offsetX = document.Setup.CropWindow == null ? 0 : document.Setup.CropWindow[0];
            double offsetY = document.Setup.CropWindow == null ? 0 : document.Setup.CropWindow[2];
            double spanX = document.Setup.CropWindow == null ? 1 : document.Setup.CropWindow[1] - document.Setup.CropWindow[0];
            double spanY = document.Setup.CropWindow == null ? 1 : document.Setup.CropWindow[3] - document.Setup.CropWindow[2];
            double x0 = offsetX + spanX * region.Left / Surface.PictureWidth;
            double x1 = offsetX + spanX * region.Right / Surface.PictureWidth;
            double y0 = offsetY + spanY * region.Top / Surface.PictureHeight;
            double y1 = offsetY + spanY * region.Bottom / Surface.PictureHeight;
            document.Setup.CropWindow = new double[] { Math.Max(0, x0), Math.Min(1, x1), Math.Max(0, y0), Math.Min(1, y1) };
            Surface.Region = null;
            regionBar.Visibility = Visibility.Collapsed;
            document.Stop();
            document.Cleanup();
            document.State = JobState.Idle;
            Owner.StartRender();
        }

        private void WholeImage()
        {
            RenderDocument document = Owner.Document;
            Surface.Region = null;
            regionBar.Visibility = Visibility.Collapsed;
            if (document != null && document.Setup.CropWindow != null)
            {
                document.Setup.CropWindow = null;
                document.Stop();
                document.Cleanup();
                document.State = JobState.Idle;
                Owner.StartRender();
            }
            Surface.Refresh();
        }
    }
}
