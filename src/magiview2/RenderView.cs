// (not in pbrt-v4) magiview2/RenderView.cs
//
// The Render page: the setup pane at the left, the viewport with its tools in the middle and the dock under it, and the right pane.
// The tools and the channel bar float over the viewport; the zoom and the exposure are the pill at the bottom of it.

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
        private readonly StackPanel toolStrip = Ui.Horizontal();
        private readonly StackPanel channelBar = Ui.Horizontal();
        private readonly Border probeHud = new Border();
        private readonly TextBlock probeText = Ui.Text("", Theme.SmallSize, Theme.TextSecondary);
        private readonly Border regionBar = new Border();
        private readonly TextBlock zoomText = Ui.Text("100%", Theme.TextSize, Theme.Text);
        private readonly TextBlock exposureText = Ui.Text("EV 0.0", Theme.TextSize, Theme.Text);
        private readonly List<FluentButton> toolButtons = new List<FluentButton>();
        private readonly ColumnDefinition leftColumn = new ColumnDefinition { Width = new GridLength(316) };
        private readonly ColumnDefinition rightColumn = new ColumnDefinition { Width = new GridLength(328) };
        private readonly RowDefinition dockRow = new RowDefinition { Height = new GridLength(200) };
        private RenderDocument attached;
        private JobState lastState = JobState.Idle;
        private string channelKey = "";
        private int tickCount;

        public RenderView(MainWindow owner) : base(owner)
        {
            ColumnDefinitions.Add(leftColumn);
            ColumnDefinitions.Add(new ColumnDefinition());
            ColumnDefinitions.Add(rightColumn);
            setup = new SetupPane(owner);
            Children.Add(setup);
            Grid center = new Grid();
            center.RowDefinitions.Add(new RowDefinition());
            center.RowDefinitions.Add(dockRow);
            Grid.SetColumn(center, 1);
            Children.Add(center);
            Grid viewportGrid = new Grid();
            viewportGrid.Children.Add(Surface);
            BuildOverlays(viewportGrid);
            center.Children.Add(viewportGrid);
            dock = new Dock(owner);
            Grid.SetRow(dock, 1);
            center.Children.Add(dock);
            right = new RightPane(owner, Surface);
            Grid.SetColumn(right, 2);
            Children.Add(right);
            Surface.ProbeMoved += (object sender, Point point) =>
            {
                ProbeValues values = ImagePipeline.Probe(Owner.Document, (int)Math.Floor(point.X), (int)Math.Floor(point.Y));
                right.ShowProbe(values);
                ShowProbeHud(values);
            };
            Surface.RegionChosen += (object sender, Rect region) => { regionBar.Visibility = Visibility.Visible; };
            Surface.ViewChanged += (object sender, EventArgs e) => zoomText.Text = Ui.Number(Surface.Zoom * 100, "F0") + "%";
        }

        public void ResetLayout()
        {
            leftColumn.Width = new GridLength(316);
            rightColumn.Width = new GridLength(328);
            dockRow.Height = new GridLength(200);
            Surface.Fit();
        }

        public void ShowConsole()
        {
            dockRow.Height = new GridLength(Math.Max(dockRow.Height.Value, 200));
            dock.ShowConsole();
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
            RefreshTools();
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
            exposureText.Text = "EV " + Ui.Number(Owner.Pipeline.ExposureStops, "+0.0;-0.0;0.0");
        }

        private void BuildOverlays(Grid host)
        {
            // The tools, at the left of the viewport
            Border tools = new Border();
            tools.HorizontalAlignment = HorizontalAlignment.Left;
            tools.VerticalAlignment = VerticalAlignment.Top;
            tools.Margin = new Thickness(Viewport.RulerSize + 10, Viewport.RulerSize + 44, 0, 0);
            tools.Background = Theme.WithAlpha(Theme.PanelColor, 235);
            tools.BorderBrush = Theme.Stroke;
            tools.BorderThickness = new Thickness(1);
            tools.CornerRadius = new CornerRadius(8);
            tools.Padding = new Thickness(3);
            StackPanel column = new StackPanel();
            AddTool(column, "", "Pan (hold the middle button anywhere)", ViewTool.Pan);
            AddTool(column, "", "Probe: read a pixel", ViewTool.Probe);
            AddTool(column, "", "Region: render only a part of the image", ViewTool.Region);
            AddTool(column, "", "Wand: select similar pixels (Mask page)", ViewTool.Wand);
            AddTool(column, "", "Brush: paint the importance mask (Mask page)", ViewTool.Brush);
            tools.Child = column;
            host.Children.Add(tools);
            // The channels, at the top right
            Border channels = new Border();
            channels.HorizontalAlignment = HorizontalAlignment.Right;
            channels.VerticalAlignment = VerticalAlignment.Top;
            channels.Margin = new Thickness(0, 10, 10, 0);
            channels.Background = Theme.WithAlpha(Theme.PanelColor, 235);
            channels.BorderBrush = Theme.Stroke;
            channels.BorderThickness = new Thickness(1);
            channels.CornerRadius = new CornerRadius(8);
            channels.Padding = new Thickness(3);
            channels.Child = channelBar;
            host.Children.Add(channels);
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
            // The zoom and the exposure, at the bottom
            Border pill = new Border();
            pill.HorizontalAlignment = HorizontalAlignment.Center;
            pill.VerticalAlignment = VerticalAlignment.Bottom;
            pill.Margin = new Thickness(0, 0, 0, 10);
            pill.Background = Theme.WithAlpha(Theme.PanelColor, 235);
            pill.BorderBrush = Theme.Stroke;
            pill.BorderThickness = new Thickness(1);
            pill.CornerRadius = new CornerRadius(18);
            pill.Padding = new Thickness(6, 2, 6, 2);
            StackPanel row = Ui.Horizontal();
            FluentButton zoomOut = new FluentButton("", null, ButtonStyle.Quiet, 28);
            zoomOut.Click += (object sender, EventArgs e) => Surface.SetZoom(Surface.Zoom / 1.25);
            zoomText.VerticalAlignment = VerticalAlignment.Center;
            zoomText.Width = 52;
            zoomText.TextAlignment = TextAlignment.Center;
            FluentButton zoomIn = new FluentButton("", null, ButtonStyle.Quiet, 28);
            zoomIn.Click += (object sender, EventArgs e) => Surface.SetZoom(Surface.Zoom * 1.25);
            FluentButton fit = new FluentButton("", null, ButtonStyle.Quiet, 28);
            fit.ToolTip = "Fit (Ctrl+0)";
            fit.Click += (object sender, EventArgs e) => Surface.Fit();
            FluentButton exposureDown = new FluentButton("", null, ButtonStyle.Quiet, 28);
            exposureDown.Click += (object sender, EventArgs e) => { Owner.Pipeline.ExposureStops -= 0.5; Owner.RefreshImage(); };
            exposureText.VerticalAlignment = VerticalAlignment.Center;
            exposureText.Width = 56;
            exposureText.TextAlignment = TextAlignment.Center;
            FluentButton exposureUp = new FluentButton("", null, ButtonStyle.Quiet, 28);
            exposureUp.Click += (object sender, EventArgs e) => { Owner.Pipeline.ExposureStops += 0.5; Owner.RefreshImage(); };
            Border divider = new Border();
            divider.Width = 1;
            divider.Margin = new Thickness(6, 6, 6, 6);
            divider.Background = Theme.Stroke;
            row.Children.Add(zoomOut);
            row.Children.Add(zoomText);
            row.Children.Add(zoomIn);
            row.Children.Add(fit);
            row.Children.Add(divider);
            row.Children.Add(exposureDown);
            row.Children.Add(exposureText);
            row.Children.Add(exposureUp);
            pill.Child = row;
            host.Children.Add(pill);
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
            FluentButton renderRegion = new FluentButton("", "Render region", ButtonStyle.Accent, 30);
            renderRegion.Click += (object sender, EventArgs e) => RenderRegion();
            FluentButton whole = new FluentButton("", "Whole image", ButtonStyle.Standard, 30);
            whole.Margin = new Thickness(6, 0, 0, 0);
            whole.Click += (object sender, EventArgs e) => WholeImage();
            regionRow.Children.Add(renderRegion);
            regionRow.Children.Add(whole);
            regionBar.Child = regionRow;
            host.Children.Add(regionBar);
        }

        private void AddTool(StackPanel column, string icon, string tip, ViewTool tool)
        {
            FluentButton button = new FluentButton(icon, null, ButtonStyle.Quiet, 34);
            button.ToolTip = tip;
            button.Margin = new Thickness(0, 1, 0, 1);
            button.Click += (object sender, EventArgs e) =>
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
                Surface.Tool = tool;
                Surface.ToolChanged();
                RefreshTools();
            };
            toolButtons.Add(button);
            column.Children.Add(button);
        }

        private void RefreshTools()
        {
            ViewTool[] order = new ViewTool[] { ViewTool.Pan, ViewTool.Probe, ViewTool.Region, ViewTool.Wand, ViewTool.Brush };
            RenderDocument document = Owner.Document;
            bool noiseAware = document != null && document.Tab != null && document.Tab.NoiseAware;
            for (int i = 0; i < toolButtons.Count; ++i)
            {
                toolButtons[i].Selected = order[i] == Surface.Tool;
                if (order[i] == ViewTool.Wand || order[i] == ViewTool.Brush)
                {
                    toolButtons[i].Enabled = noiseAware;
                }
            }
        }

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
            channelBar.Children.Clear();
            int shown = 0;
            foreach (ChannelGroup group in pipeline.Groups)
            {
                if (group.IsLightGroup || ChannelModel.IsImportance(group) || (ChannelModel.IsPolarisation(group) && group.Name != "dolp" && group.Name != "aolp" && group.Name != "stokes.S0"))
                {
                    continue;
                }
                if (shown++ >= 8)
                {
                    break;
                }
                ChannelGroup captured = group;
                string title = group.IsComposite ? "Beauty" : (group.Name == "dolp" ? "DoP" : (group.Name == "stokes.S0" ? "Stokes" : group.Title));
                FluentButton button = new FluentButton(null, title, ButtonStyle.Quiet, 28);
                button.Selected = pipeline.ShownGroup == group.Name;
                button.Click += (object sender, EventArgs e) =>
                {
                    pipeline.ShownGroup = captured.Name;
                    pipeline.ShownComponent = -1;
                    Owner.RefreshImage();
                };
                channelBar.Children.Add(button);
            }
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
