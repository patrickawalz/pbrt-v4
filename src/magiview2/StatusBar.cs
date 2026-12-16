// (not in pbrt-v4) magiview2/StatusBar.cs
//
// The bar at the bottom of the window: the state of the render, the samples per pixel, the time, the noise, the speed, the memory and the
// threads at the left; what the render is (unbiased, polarised, spectral, the sampler and the size of the image) in the middle; and at the
// right the zoom of the image (100% is one pixel of the image on one pixel of the screen) and its exposure.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace magiview2
{
    // StatusBar Definition
    public sealed class StatusBar : Border
    {
        private readonly MainWindow window;
        private readonly System.Windows.Shapes.Ellipse ring = new System.Windows.Shapes.Ellipse();
        private readonly TextBlock state = Ui.Text("Ready", Theme.SmallSize, Theme.Text);
        private readonly TextBlock numbers = Ui.Text("", Theme.SmallSize, Theme.TextSecondary);
        private readonly StackPanel chips = Ui.Horizontal();
        private readonly StackPanel view = Ui.Horizontal();
        private readonly TextBox zoomBox = new TextBox();
        private readonly TextBlock exposureText = Ui.Text("EV 0.0", Theme.SmallSize, Theme.Text);

        public StatusBar(MainWindow window)
        {
            this.window = window;
            Background = Theme.WithAlpha(Theme.PanelColor, 200);
            BorderBrush = Theme.Stroke;
            BorderThickness = new Thickness(0, 1, 0, 0);
            Grid grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            StackPanel left = Ui.Horizontal();
            left.VerticalAlignment = VerticalAlignment.Center;
            left.Margin = new Thickness(12, 0, 0, 0);
            ring.Width = 10;
            ring.Height = 10;
            ring.StrokeThickness = 2;
            ring.Stroke = Theme.TextTertiary;
            ring.Margin = new Thickness(0, 0, 8, 0);
            state.Margin = new Thickness(0, 0, 14, 0);
            left.Children.Add(ring);
            left.Children.Add(state);
            left.Children.Add(numbers);
            grid.Children.Add(left);
            chips.VerticalAlignment = VerticalAlignment.Center;
            chips.Margin = new Thickness(0, 0, 12, 0);
            Grid.SetColumn(chips, 1);
            grid.Children.Add(chips);
            BuildView();
            Grid.SetColumn(view, 2);
            grid.Children.Add(view);
            Child = grid;
        }

        // The zoom and the exposure of the viewport of the page that is shown (the numbers are made again every tenth of a second)
        public void RefreshView(Viewport surface)
        {
            bool has = surface != null && surface.PictureWidth > 0;
            view.Visibility = surface == null ? Visibility.Collapsed : Visibility.Visible;
            if (!has)
            {
                return;
            }
            if (!zoomBox.IsKeyboardFocused)
            {
                zoomBox.Text = ZoomModel.Format(surface.ZoomPercent);
            }
            exposureText.Text = "EV " + Ui.Number(window.Pipeline.ExposureStops, "+0.0;-0.0;0.0");
        }

        public void Refresh(RenderDocument document, ImagePipeline pipeline)
        {
            chips.Children.Clear();
            if (document == null)
            {
                state.Text = "No scene open";
                numbers.Text = "Open a scene (Ctrl+O) or drop a .pbrt file on the window";
                ring.Stroke = Theme.TextTertiary;
                return;
            }
            state.Text = document.StateWords;
            ring.Stroke = document.State == JobState.Running ? Theme.Accent : (document.State == JobState.Paused ? Theme.Warning : (document.State == JobState.Failed ? Theme.Danger : (document.State == JobState.Idle || document.State == JobState.Queued ? Theme.TextTertiary : Theme.Ok)));
            double noise = document.NoiseHistory.Count > 0 ? document.NoiseHistory[document.NoiseHistory.Count - 1].Noise : 0;
            double samples = document.Width > 0 && document.LastElapsed > 0 ? document.LastSpp * document.Width * document.Height / document.LastElapsed / 1e6 : 0;
            double memory = document.Tab != null ? document.Tab.ProcessMemory : 0;
            string text = Ui.Number(document.LastSpp, "F0") + " spp   " + Ui.Duration(document.LastElapsed);
            if (noise > 0)
            {
                text += "   noise " + Ui.Number(noise, "F3");
            }
            if (samples > 0)
            {
                text += "   " + Ui.Number(samples, "F2") + " Msamples/s";
            }
            if (memory > 0)
            {
                text += "   " + Ui.Number(memory / 1024, "F1") + " GB";
            }
            text += "   " + document.Threads + " threads";
            if (document.State == JobState.Failed)
            {
                text = document.Failure;
            }
            numbers.Text = text;
            bool unbiased = document.Setup.BiasWarnings().Count == 0;
            chips.Children.Add(Chip(unbiased ? "Unbiased" : "Check bias", unbiased ? Theme.Ok : Theme.Warning));
            chips.Children.Add(Chip(document.Setup.Polarised ? "Polarised" : "Unpolarised", Theme.TextSecondary));
            chips.Children.Add(Chip("Spectral", Theme.TextSecondary));
            chips.Children.Add(Chip(document.Setup.IsMlt ? "chains of " + document.Setup.PathEstimator : document.Setup.Sampler + " sampler", Theme.TextTertiary));
            if (pipeline.Width > 0)
            {
                chips.Children.Add(Chip(pipeline.Width + " × " + pipeline.Height, Theme.TextTertiary));
            }
        }

        // Private Methods
        private void BuildView()
        {
            view.VerticalAlignment = VerticalAlignment.Center;
            view.Margin = new Thickness(0, 0, 8, 0);
            FluentButton zoomOut = new FluentButton("", null, ButtonStyle.Quiet, 24);
            zoomOut.ToolTip = "Zoom out (Ctrl+-)";
            zoomOut.Click += (object sender, EventArgs e) => Act((Viewport surface) => surface.ZoomOut());
            zoomBox.Width = 58;
            zoomBox.Height = 22;
            zoomBox.FontSize = Theme.SmallSize;
            zoomBox.FontFamily = Theme.Mono;
            zoomBox.Foreground = Theme.Text;
            zoomBox.CaretBrush = Theme.Text;
            zoomBox.Background = Theme.Transparent;
            zoomBox.BorderThickness = new Thickness(0);
            zoomBox.TextAlignment = TextAlignment.Center;
            zoomBox.VerticalContentAlignment = VerticalAlignment.Center;
            zoomBox.ToolTip = "Zoom: type 150, 150% or 1:2";
            zoomBox.KeyDown += (object sender, KeyEventArgs e) =>
            {
                if (e.Key == Key.Enter)
                {
                    double percent;
                    if (ZoomModel.TryParse(zoomBox.Text, out percent))
                    {
                        Act((Viewport surface) => surface.SetZoomPercent(percent));
                    }
                    Keyboard.ClearFocus();
                    e.Handled = true;
                }
                else if (e.Key == Key.Escape)
                {
                    Keyboard.ClearFocus();
                    e.Handled = true;
                }
            };
            zoomBox.LostKeyboardFocus += (object sender, KeyboardFocusChangedEventArgs e) => RefreshView(window.ActiveViewport);
            FluentButton zoomIn = new FluentButton("", null, ButtonStyle.Quiet, 24);
            zoomIn.ToolTip = "Zoom in (Ctrl+=)";
            zoomIn.Click += (object sender, EventArgs e) => Act((Viewport surface) => surface.ZoomIn());
            FluentButton fit = new FluentButton(null, "Fit", ButtonStyle.Quiet, 24);
            fit.ToolTip = "Fit the image to the window (Ctrl+0)";
            fit.Click += (object sender, EventArgs e) => Act((Viewport surface) => surface.Fit());
            FluentButton actual = new FluentButton(null, "1:1", ButtonStyle.Quiet, 24);
            actual.ToolTip = "One image pixel on one pixel of the screen (Ctrl+1)";
            actual.Click += (object sender, EventArgs e) => Act((Viewport surface) => surface.SetZoomPercent(100));
            Border divider = new Border();
            divider.Width = 1;
            divider.Margin = new Thickness(8, 5, 8, 5);
            divider.Background = Theme.Stroke;
            FluentButton exposureDown = new FluentButton("", null, ButtonStyle.Quiet, 24);
            exposureDown.ToolTip = "Darker by half a stop";
            exposureDown.Click += (object sender, EventArgs e) => { window.Pipeline.ExposureStops -= 0.5; window.RefreshImage(); };
            exposureText.VerticalAlignment = VerticalAlignment.Center;
            exposureText.Width = 54;
            exposureText.TextAlignment = TextAlignment.Center;
            exposureText.FontFamily = Theme.Mono;
            FluentButton exposureUp = new FluentButton("", null, ButtonStyle.Quiet, 24);
            exposureUp.ToolTip = "Brighter by half a stop";
            exposureUp.Click += (object sender, EventArgs e) => { window.Pipeline.ExposureStops += 0.5; window.RefreshImage(); };
            view.Children.Add(zoomOut);
            view.Children.Add(zoomBox);
            view.Children.Add(zoomIn);
            view.Children.Add(fit);
            view.Children.Add(actual);
            view.Children.Add(divider);
            view.Children.Add(exposureDown);
            view.Children.Add(exposureText);
            view.Children.Add(exposureUp);
        }

        private void Act(Action<Viewport> action)
        {
            Viewport surface = window.ActiveViewport;
            if (surface != null)
            {
                action(surface);
            }
        }

        private static UIElement Chip(string text, Brush brush)
        {
            TextBlock block = Ui.Text(text, Theme.SmallSize, brush);
            block.Margin = new Thickness(14, 0, 0, 0);
            return block;
        }
    }
}
