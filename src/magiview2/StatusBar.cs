// (not in pbrt-v4) magiview2/StatusBar.cs
//
// The bar at the bottom of the window: the state of the render, the samples per pixel, the time, the noise, the speed, the memory and the
// threads at the left, and at the right what the render is (unbiased, polarised, spectral, the sampler and the size of the image).

using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace magiview2
{
    // StatusBar Definition
    public sealed class StatusBar : Border
    {
        private readonly System.Windows.Shapes.Ellipse ring = new System.Windows.Shapes.Ellipse();
        private readonly TextBlock state = Ui.Text("Ready", Theme.SmallSize, Theme.Text);
        private readonly TextBlock numbers = Ui.Text("", Theme.SmallSize, Theme.TextSecondary);
        private readonly StackPanel right = Ui.Horizontal();

        public StatusBar()
        {
            Background = Theme.WithAlpha(Theme.PanelColor, 200);
            BorderBrush = Theme.Stroke;
            BorderThickness = new Thickness(0, 1, 0, 0);
            Grid grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition());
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
            right.VerticalAlignment = VerticalAlignment.Center;
            right.Margin = new Thickness(0, 0, 12, 0);
            Grid.SetColumn(right, 1);
            grid.Children.Add(right);
            Child = grid;
        }

        public void Refresh(RenderDocument document, ImagePipeline pipeline)
        {
            right.Children.Clear();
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
            right.Children.Add(Chip(unbiased ? "Unbiased" : "Check bias", unbiased ? Theme.Ok : Theme.Warning));
            right.Children.Add(Chip(document.Setup.Polarised ? "Polarised" : "Unpolarised", Theme.TextSecondary));
            right.Children.Add(Chip("Spectral", Theme.TextSecondary));
            right.Children.Add(Chip("independent sampler", Theme.TextTertiary));
            if (pipeline.Width > 0)
            {
                right.Children.Add(Chip(pipeline.Width + " × " + pipeline.Height, Theme.TextTertiary));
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
