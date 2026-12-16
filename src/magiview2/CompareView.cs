// (not in pbrt-v4) magiview2/CompareView.cs
//
// The Compare page: two renders (A and B, and a reference) side by side, with a slider, as their difference, or flickering; the numbers of
// each (samples per pixel, time, mean, noise), how much cheaper one is than the other to the same noise (the comparison is at equal time:
// the noise squared times the time), whether the means agree (two unbiased techniques have the same mean), and the noise against time.

using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace magiview2
{
    // CompareView Definition
    public sealed class CompareView : ViewBase
    {
        private const string LiveName = "Live render";

        private readonly Grid stage = new Grid();
        private readonly StackPanel metrics = new StackPanel();
        private readonly HistogramView histogram = new HistogramView();
        private readonly NoiseChart chart = new NoiseChart();
        private readonly Segmented modes;
        private readonly Dropdown aPicker = new Dropdown(new string[] { "-" }, 0);
        private readonly Dropdown bPicker = new Dropdown(new string[] { "-" }, 0);
        private readonly Dropdown refPicker = new Dropdown(new string[] { "-" }, 0);
        private readonly Dropdown normalise = new Dropdown(new string[] { "No normalisation", "Match the mean" }, 0);
        private readonly DispatcherTimer flicker = new DispatcherTimer();
        private readonly List<RunRecord> runs = new List<RunRecord>();
        private RunRecord a;
        private RunRecord b;
        private RunRecord reference;
        private bool flickerShowsA = true;
        private double sliderPosition = 0.5;
        private int runCount = -1;
        private bool building;

        public CompareView(MainWindow owner) : base(owner)
        {
            RowDefinitions.Add(new RowDefinition { Height = new GridLength(48) });
            RowDefinitions.Add(new RowDefinition());
            RowDefinitions.Add(new RowDefinition { Height = new GridLength(180) });
            ColumnDefinitions.Add(new ColumnDefinition());
            ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(340) });
            Border bar = new Border();
            bar.Background = Theme.WithAlpha(Theme.PanelColor, 230);
            bar.BorderBrush = Theme.Stroke;
            bar.BorderThickness = new Thickness(0, 0, 0, 1);
            StackPanel row = Ui.Horizontal();
            row.VerticalAlignment = VerticalAlignment.Center;
            row.Margin = new Thickness(12, 0, 12, 0);
            row.Children.Add(Picker("A", aPicker));
            row.Children.Add(Picker("B", bPicker));
            row.Children.Add(Picker("Reference", refPicker));
            modes = new Segmented(new string[] { "Side by side", "Slider", "Difference", "Flicker" }, 0);
            modes.Margin = new Thickness(12, 0, 0, 0);
            modes.SelectionChanged += (object sender, EventArgs e) => Show();
            row.Children.Add(modes);
            normalise.Width = 170;
            normalise.Margin = new Thickness(12, 0, 0, 0);
            normalise.SelectionChanged += (object sender, EventArgs e) => Show();
            row.Children.Add(normalise);
            bar.Child = row;
            Grid.SetColumnSpan(bar, 2);
            Children.Add(bar);
            Grid.SetRow(stage, 1);
            stage.Background = Theme.Viewport;
            Children.Add(stage);
            Border right = new Border();
            right.Background = Theme.WithAlpha(Theme.PanelColor, 230);
            right.BorderBrush = Theme.Stroke;
            right.BorderThickness = new Thickness(1, 0, 0, 0);
            StackPanel rightStack = new StackPanel();
            rightStack.Margin = new Thickness(12);
            rightStack.Children.Add(Ui.Card(metrics, 12));
            StackPanel histogramBox = new StackPanel();
            histogramBox.Children.Add(Ui.CardTitle("Histogram of A"));
            histogramBox.Children.Add(histogram);
            Border histogramCard = Ui.Card(histogramBox, 12);
            histogramCard.Margin = new Thickness(0, 10, 0, 0);
            rightStack.Children.Add(histogramCard);
            right.Child = Ui.Scroll(rightStack);
            Grid.SetRow(right, 1);
            Grid.SetColumn(right, 1);
            Children.Add(right);
            Border dock = new Border();
            dock.Background = Theme.WithAlpha(Theme.PanelColor, 230);
            dock.BorderBrush = Theme.Stroke;
            dock.BorderThickness = new Thickness(0, 1, 0, 0);
            StackPanel dockStack = new StackPanel();
            chart.Height = 130;
            chart.Margin = new Thickness(12, 0, 12, 0);
            TextBlock dockTitle = Ui.Text("Noise against time", Theme.TitleSize, Theme.Text, FontWeights.SemiBold);
            dockTitle.Margin = new Thickness(12, 8, 0, 4);
            dockStack.Children.Add(dockTitle);
            dockStack.Children.Add(chart);
            dock.Child = dockStack;
            Grid.SetRow(dock, 2);
            Grid.SetColumnSpan(dock, 2);
            Children.Add(dock);
            aPicker.SelectionChanged += (object sender, EventArgs e) => { if (!building) { a = Run(aPicker.SelectedIndex); Show(); } };
            bPicker.SelectionChanged += (object sender, EventArgs e) => { if (!building) { b = Run(bPicker.SelectedIndex); Show(); } };
            refPicker.SelectionChanged += (object sender, EventArgs e) => { if (!building) { reference = Run(refPicker.SelectedIndex); Show(); } };
            flicker.Interval = TimeSpan.FromMilliseconds(600);
            flicker.Tick += (object sender, EventArgs e) => { flickerShowsA = !flickerShowsA; if (modes.SelectedIndex == 3) { Show(); } };
            Loaded += (object sender, RoutedEventArgs e) => { if (modes.SelectedIndex == 3) { flicker.Start(); } };
            Unloaded += (object sender, RoutedEventArgs e) => flicker.Stop();
        }

        // The renders that the Queue page chose
        public void Choose(RunRecord first, RunRecord second)
        {
            Collect();
            a = first;
            b = second;
            Fill();
            Show();
        }

        public override void Shown()
        {
            runCount = -1;
            Tick();
        }

        public override void DocumentChanged()
        {
            Tick();
        }

        public override void Tick()
        {
            int count = 0;
            foreach (RenderDocument document in Owner.Workspace.Documents)
            {
                count += document.Records.Count + (document.LatestRgb != null ? 1 : 0);
            }
            if (count != runCount)
            {
                runCount = count;
                Collect();
                if (a == null && runs.Count > 0)
                {
                    a = runs[runs.Count - 1];
                }
                if (b == null && runs.Count > 1)
                {
                    b = runs[runs.Count - 2];
                }
                Fill();
                Show();
            }
        }

        // The renders that can be compared: those that were kept, and the live image of each scene (a copy of it as it is now)
        private void Collect()
        {
            runs.Clear();
            foreach (RenderDocument document in Owner.Workspace.Documents)
            {
                runs.AddRange(document.Records);
                if (document.LatestRgb != null && document.IsActive)
                {
                    RunRecord live = RunRecord.Make(document.Name + " (" + LiveName.ToLowerInvariant() + ")", document.Setup.Summary(), document.LastSpp, document.Seed, document.LastElapsed, document.Width, document.Height, (float[])document.LatestRgb.Clone());
                    live.History.AddRange(document.NoiseHistory);
                    runs.Add(live);
                }
            }
        }

        private RunRecord Run(int index)
        {
            return index > 0 && index - 1 < runs.Count ? runs[index - 1] : null;
        }

        private void Fill()
        {
            building = true;
            List<string> names = new List<string>();
            names.Add("None");
            foreach (RunRecord run in runs)
            {
                names.Add(run.Title + " · " + run.SamplesLine);
            }
            aPicker.SetItems(names, a == null ? 0 : runs.IndexOf(a) + 1);
            bPicker.SetItems(names, b == null ? 0 : runs.IndexOf(b) + 1);
            refPicker.SetItems(names, reference == null ? 0 : runs.IndexOf(reference) + 1);
            building = false;
        }

        private UIElement Picker(string title, Dropdown picker)
        {
            StackPanel box = Ui.Horizontal();
            box.Margin = new Thickness(0, 0, 12, 0);
            TextBlock name = Ui.Text(title, Theme.TextSize, Theme.TextSecondary);
            name.VerticalAlignment = VerticalAlignment.Center;
            name.Margin = new Thickness(0, 0, 6, 0);
            picker.Width = 230;
            box.Children.Add(name);
            box.Children.Add(picker);
            return box;
        }

        private void Show()
        {
            stage.Children.Clear();
            stage.ColumnDefinitions.Clear();
            if (modes.SelectedIndex == 3)
            {
                flicker.Start();
            }
            else
            {
                flicker.Stop();
            }
            double exposureB = 0;
            if (normalise.SelectedIndex == 1 && a != null && b != null && b.Mean > 1e-9)
            {
                exposureB = Math.Log(a.Mean / b.Mean, 2);
            }
            if (a == null)
            {
                stage.Children.Add(Message("Choose a render for A (renders that end or are stopped are kept; a render that is going on can be chosen too)."));
            }
            else if (modes.SelectedIndex == 0)
            {
                stage.ColumnDefinitions.Add(new ColumnDefinition());
                stage.ColumnDefinitions.Add(new ColumnDefinition());
                UIElement left = Panel("A", a, 0);
                stage.Children.Add(left);
                if (b != null)
                {
                    UIElement rightPanel = Panel("B", b, exposureB);
                    Grid.SetColumn(rightPanel, 1);
                    stage.Children.Add(rightPanel);
                }
            }
            else if (modes.SelectedIndex == 1 && b != null)
            {
                stage.Children.Add(SliderView(exposureB));
            }
            else if (modes.SelectedIndex == 2 && b != null)
            {
                double largest;
                byte[] difference = ImageStatistics.DifferencePicture(a, b, out largest);
                if (difference == null)
                {
                    stage.Children.Add(Message("The two renders are not the same size, so their difference cannot be shown."));
                }
                else
                {
                    WriteableBitmap bitmap = new WriteableBitmap(a.Width, a.Height, 96, 96, PixelFormats.Bgr32, null);
                    bitmap.WritePixels(new Int32Rect(0, 0, a.Width, a.Height), difference, 4 * a.Width, 0);
                    stage.Children.Add(Framed(bitmap, "|A − B|  ·  white is " + Ui.Number(largest, "G3") + "  ·  luminance, square root scale"));
                }
            }
            else if (modes.SelectedIndex == 3 && b != null)
            {
                stage.Children.Add(flickerShowsA ? Panel("A", a, 0) : Panel("B", b, exposureB));
            }
            else
            {
                stage.Children.Add(Panel("A", a, 0));
            }
            RefreshMetrics();
            RefreshChart();
            if (a != null)
            {
                byte[] bgra = Pictures.ToBgra(a.Rgb, a.Width, a.Height, 0);
                histogram.SetPixels(bgra, a.Width, a.Height);
            }
        }

        private UIElement Message(string text)
        {
            TextBlock block = Ui.Text(text, Theme.TextSize, Theme.TextTertiary);
            block.HorizontalAlignment = HorizontalAlignment.Center;
            block.VerticalAlignment = VerticalAlignment.Center;
            return block;
        }

        // A picture with the label bar under it
        private UIElement Panel(string letter, RunRecord run, double exposure)
        {
            Grid grid = new Grid();
            grid.Margin = new Thickness(10);
            grid.RowDefinitions.Add(new RowDefinition());
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Image image = new Image();
            image.Source = Pictures.FromRgb(run.Rgb, run.Width, run.Height, exposure);
            image.Stretch = Stretch.Uniform;
            grid.Children.Add(image);
            Border label = new Border();
            label.Background = Theme.Card;
            label.Padding = new Thickness(10, 6, 10, 6);
            label.Margin = new Thickness(0, 6, 0, 0);
            label.CornerRadius = new CornerRadius(6);
            StackPanel words = new StackPanel();
            words.Children.Add(Ui.Text(letter + ": " + run.Title, Theme.TextSize, Theme.Text, FontWeights.SemiBold));
            words.Children.Add(Ui.Text(run.SamplesLine + "  ·  " + run.TimeLine + "  ·  mean " + Ui.Number(run.Mean, "F4"), Theme.SmallSize, Theme.TextSecondary));
            label.Child = words;
            Grid.SetRow(label, 1);
            grid.Children.Add(label);
            return grid;
        }

        private UIElement Framed(BitmapSource bitmap, string text)
        {
            Grid grid = new Grid();
            grid.Margin = new Thickness(10);
            grid.RowDefinitions.Add(new RowDefinition());
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Image image = new Image();
            image.Source = bitmap;
            image.Stretch = Stretch.Uniform;
            grid.Children.Add(image);
            Border label = new Border();
            label.Background = Theme.Card;
            label.Padding = new Thickness(10, 6, 10, 6);
            label.Margin = new Thickness(0, 6, 0, 0);
            label.CornerRadius = new CornerRadius(6);
            label.Child = Ui.Text(text, Theme.TextSize, Theme.Text);
            Grid.SetRow(label, 1);
            grid.Children.Add(label);
            return grid;
        }

        // A on the left of the divider and B on the right of it; the divider follows the pointer
        private UIElement SliderView(double exposureB)
        {
            Grid grid = new Grid();
            grid.Margin = new Thickness(10);
            grid.RowDefinitions.Add(new RowDefinition());
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid pictures = new Grid();
            Image imageA = new Image();
            imageA.Source = Pictures.FromRgb(a.Rgb, a.Width, a.Height, 0);
            imageA.Stretch = Stretch.Uniform;
            Image imageB = new Image();
            imageB.Source = Pictures.FromRgb(b.Rgb, b.Width, b.Height, exposureB);
            imageB.Stretch = Stretch.Uniform;
            pictures.Children.Add(imageA);
            pictures.Children.Add(imageB);
            Border line = new Border();
            line.Width = 2;
            line.Background = Theme.Accent;
            line.HorizontalAlignment = HorizontalAlignment.Left;
            pictures.Children.Add(line);
            Action place = () =>
            {
                double width = pictures.ActualWidth;
                double x = sliderPosition * width;
                imageB.Clip = new RectangleGeometry(new Rect(x, 0, Math.Max(0, width - x), pictures.ActualHeight));
                line.Margin = new Thickness(x - 1, 0, 0, 0);
            };
            pictures.SizeChanged += (object sender, SizeChangedEventArgs e) => place();
            pictures.Background = Theme.Transparent;
            pictures.MouseMove += (object sender, MouseEventArgs e) =>
            {
                if (e.LeftButton == MouseButtonState.Pressed)
                {
                    sliderPosition = Math.Max(0, Math.Min(1, e.GetPosition(pictures).X / Math.Max(1, pictures.ActualWidth)));
                    place();
                }
            };
            pictures.MouseLeftButtonDown += (object sender, MouseButtonEventArgs e) =>
            {
                sliderPosition = Math.Max(0, Math.Min(1, e.GetPosition(pictures).X / Math.Max(1, pictures.ActualWidth)));
                place();
            };
            grid.Children.Add(pictures);
            Border label = new Border();
            label.Background = Theme.Card;
            label.Padding = new Thickness(10, 6, 10, 6);
            label.Margin = new Thickness(0, 6, 0, 0);
            label.CornerRadius = new CornerRadius(6);
            label.Child = Ui.Text("A: " + a.Title + " · " + a.SamplesLine + " · " + a.TimeLine + "      B: " + b.Title + " · " + b.SamplesLine + " · " + b.TimeLine, Theme.SmallSize, Theme.Text);
            Grid.SetRow(label, 1);
            grid.Children.Add(label);
            return grid;
        }

        private void RefreshMetrics()
        {
            metrics.Children.Clear();
            metrics.Children.Add(Ui.CardTitle("Efficiency"));
            if (a == null || b == null)
            {
                metrics.Children.Add(Ui.Text("Choose two renders to compare them.", Theme.SmallSize, Theme.TextTertiary));
                return;
            }
            double efficiency = ImageStatistics.Efficiency(a, b);
            string words = efficiency <= 0 ? "not known yet" : (efficiency >= 1 ? "A is " + Ui.Number(efficiency, "F2") + "× as efficient as B" : "B is " + Ui.Number(1 / efficiency, "F2") + "× as efficient as A");
            TextBlock headline = Ui.Text(words, 15, efficiency >= 1 ? Theme.Ok : Theme.Text, FontWeights.SemiBold);
            headline.Margin = new Thickness(0, 0, 0, 4);
            metrics.Children.Add(headline);
            TextBlock note = Ui.Text("At equal time: the noise squared times the time, which is the same for both only if they are as good.", Theme.SmallSize, Theme.TextTertiary);
            note.TextWrapping = TextWrapping.Wrap;
            metrics.Children.Add(note);
            metrics.Children.Add(Ui.Separator());
            metrics.Children.Add(Metric("A", a));
            metrics.Children.Add(Metric("B", b));
            if (reference != null)
            {
                metrics.Children.Add(Metric("Ref", reference));
            }
            metrics.Children.Add(Ui.Separator());
            double difference = ImageStatistics.MeanDifferencePercent(a, b);
            bool agree = difference < 1;
            StackPanel check = Ui.Horizontal();
            check.Children.Add(Ui.Icon(agree ? "" : "", 14, agree ? Theme.Ok : Theme.Warning));
            TextBlock result = Ui.Text(agree ? "Means agree within " + Ui.Number(difference, "F2") + " %" : "Means differ by " + Ui.Number(difference, "F2") + " %", Theme.TextSize, Theme.Text);
            result.Margin = new Thickness(8, 0, 0, 0);
            check.Children.Add(result);
            metrics.Children.Add(check);
            TextBlock explain = Ui.Text(agree ? "Two unbiased techniques have the same mean image." : "A difference this large, once the noise is low, means one of the two is biased, or that the setups are not the same scene.", Theme.SmallSize, Theme.TextTertiary);
            explain.TextWrapping = TextWrapping.Wrap;
            explain.Margin = new Thickness(0, 4, 0, 0);
            metrics.Children.Add(explain);
        }

        private UIElement Metric(string letter, RunRecord run)
        {
            StackPanel box = new StackPanel();
            box.Margin = new Thickness(0, 3, 0, 3);
            box.Children.Add(Ui.Text(letter + "  " + run.Title, Theme.TextSize, Theme.Text, FontWeights.SemiBold));
            box.Children.Add(Ui.Text(run.SamplesLine + " · " + Ui.Number(run.Seconds, "F1") + " s · mean " + Ui.Number(run.Mean, "F4") + " · noise " + Ui.Number(run.Noise, "F4"), Theme.SmallSize, Theme.TextSecondary));
            return box;
        }

        private void RefreshChart()
        {
            chart.Series.Clear();
            AddSeries("A", a, Theme.AccentColor);
            AddSeries("B", b, Color.FromRgb(0xff, 0xb9, 0x00));
            AddSeries("Ref", reference, Color.FromRgb(0x9a, 0x9a, 0x9a));
            chart.InvalidateVisual();
        }

        private void AddSeries(string name, RunRecord run, Color colour)
        {
            if (run == null)
            {
                return;
            }
            ChartSeries series = new ChartSeries();
            series.Name = name + ": " + run.Title;
            series.Colour = colour;
            foreach (NoisePoint point in run.History)
            {
                series.Points.Add(new Point(point.Seconds, point.Noise));
            }
            if (series.Points.Count == 0 && run.Seconds > 0 && run.Noise > 0)
            {
                series.Points.Add(new Point(run.Seconds, run.Noise));
            }
            chart.Series.Add(series);
        }
    }
}
