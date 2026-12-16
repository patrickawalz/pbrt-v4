// (not in pbrt-v4) magiview2/Dock.cs
//
// The dock under the viewport: the console (what the render processes and the program write), the statistics (the noise against the time
// of this render and of the ones that were kept), the farm (this computer) and the scene information.

using System;
using System.Collections.Generic;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using magiview;

namespace magiview2
{
    // ConsoleBuffer Definition: what the program writes, kept for the console pane (any thread writes; the window reads)
    public static class ConsoleBuffer
    {
        private static readonly StringBuilder text = new StringBuilder();
        private static readonly object gate = new object();
        private static bool hooked;
        private static int version;

        public static void Hook()
        {
            if (hooked)
            {
                return;
            }
            hooked = true;
            ConsoleWindow.Written += (string written) =>
            {
                lock (gate)
                {
                    text.Append(written);
                    if (text.Length > 400000)
                    {
                        text.Remove(0, text.Length - 200000);
                    }
                    ++version;
                }
            };
        }

        public static int Version
        {
            get { lock (gate) { return version; } }
        }

        public static string Text
        {
            get { lock (gate) { return text.ToString(); } }
        }
    }

    // Dock Definition
    public sealed class Dock : Border
    {
        private readonly MainWindow window;
        private readonly Segmented tabs;
        private readonly Grid body = new Grid();
        private readonly TextBox console = new TextBox();
        private readonly NoiseChart chart = new NoiseChart();
        private readonly StackPanel statistics = new StackPanel();
        private readonly StackPanel farm = new StackPanel();
        private readonly StackPanel info = new StackPanel();
        private readonly Grid statisticsPage = new Grid();
        private int shownVersion = -1;
        private int tab;

        // The dock is asked to hide (the layout of the page does it)
        public event EventHandler HideRequested;

        public Dock(MainWindow window)
        {
            this.window = window;
            ConsoleBuffer.Hook();
            Grid grid = new Grid();
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(40) });
            grid.RowDefinitions.Add(new RowDefinition());
            tabs = new Segmented(new string[] { "Console", "Statistics", "Farm", "Scene info" }, 0, 28);
            tabs.HorizontalAlignment = HorizontalAlignment.Left;
            tabs.VerticalAlignment = VerticalAlignment.Center;
            tabs.Margin = new Thickness(10, 0, 0, 0);
            tabs.SelectionChanged += (object sender, EventArgs e) => { tab = tabs.SelectedIndex; ShowTab(); };
            grid.Children.Add(tabs);
            FluentButton hide = new FluentButton("\uE70D", null, ButtonStyle.Quiet, 26);
            hide.ToolTip = "Hide the dock (" + PaneLayout.KeysOf(PaneEdge.Bottom) + ")";
            hide.HorizontalAlignment = HorizontalAlignment.Right;
            hide.VerticalAlignment = VerticalAlignment.Center;
            hide.Margin = new Thickness(0, 0, 8, 0);
            hide.Click += (object sender, EventArgs e) =>
            {
                if (HideRequested != null)
                {
                    HideRequested(this, EventArgs.Empty);
                }
            };
            grid.Children.Add(hide);
            console.IsReadOnly = true;
            console.FontFamily = Theme.Mono;
            console.FontSize = 11;
            console.Background = Theme.Transparent;
            console.Foreground = Theme.TextSecondary;
            console.BorderThickness = new Thickness(0);
            console.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            console.HorizontalScrollBarVisibility = ScrollBarVisibility.Auto;
            console.Margin = new Thickness(10, 0, 10, 6);
            statisticsPage.ColumnDefinitions.Add(new ColumnDefinition());
            statisticsPage.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(280) });
            chart.Margin = new Thickness(10, 0, 10, 10);
            statisticsPage.Children.Add(chart);
            statistics.Margin = new Thickness(0, 0, 10, 10);
            Grid.SetColumn(statistics, 1);
            statisticsPage.Children.Add(statistics);
            Grid.SetRow(body, 1);
            grid.Children.Add(body);
            Child = grid;
            ShowTab();
        }

        public void ShowConsole()
        {
            SelectTab(0);
        }

        public void SelectTab(int index)
        {
            tabs.SelectedIndex = index;
            tab = index;
            ShowTab();
        }

        private void ShowTab()
        {
            body.Children.Clear();
            switch (tab)
            {
            case 0:
                body.Children.Add(console);
                shownVersion = -1;
                break;
            case 1:
                body.Children.Add(statisticsPage);
                break;
            case 2:
                farm.Margin = new Thickness(14, 4, 14, 8);
                body.Children.Add(Ui.Scroll(farm));
                break;
            default:
                info.Margin = new Thickness(14, 4, 14, 8);
                body.Children.Add(Ui.Scroll(info));
                break;
            }
            Refresh();
        }

        public void Refresh()
        {
            RenderDocument document = window.Document;
            if (tab == 0)
            {
                int version = ConsoleBuffer.Version;
                if (version != shownVersion)
                {
                    shownVersion = version;
                    console.Text = ConsoleBuffer.Text;
                    console.ScrollToEnd();
                }
            }
            else if (tab == 1)
            {
                RefreshStatistics(document);
            }
            else if (tab == 2)
            {
                farm.Children.Clear();
                farm.Children.Add(Ui.Row("This computer", Environment.ProcessorCount + " logical processors", Ui.Text(document == null ? "idle" : document.StateWords, Theme.TextSize, Theme.Text)));
                if (document != null && document.Tab != null)
                {
                    farm.Children.Add(Ui.Row("Threads in use", document.Name, Ui.Text(document.Tab.Threads.ToString(), Theme.TextSize, Theme.Text)));
                    farm.Children.Add(Ui.Row("Memory", "render process", Ui.Text(Ui.Number(document.Tab.ProcessMemory, "F0") + " MB", Theme.TextSize, Theme.Text)));
                }
            }
            else
            {
                RefreshInfo(document);
            }
        }

        private void RefreshStatistics(RenderDocument document)
        {
            chart.Series.Clear();
            statistics.Children.Clear();
            if (document == null)
            {
                chart.InvalidateVisual();
                return;
            }
            ChartSeries live = new ChartSeries();
            live.Name = "this render";
            live.Colour = Theme.AccentColor;
            foreach (NoisePoint point in document.NoiseHistory)
            {
                live.Points.Add(new Point(point.Seconds, point.Noise));
            }
            chart.Series.Add(live);
            if (live.Points.Count > 0)
            {
                // (the reference: noise falls as one over the root of the time)
                ChartSeries reference = new ChartSeries();
                reference.Name = "1/√t";
                reference.Colour = Color.FromRgb(0x9a, 0x9a, 0x9a);
                reference.Dashed = true;
                Point first = live.Points[0];
                Point last = live.Points[live.Points.Count - 1];
                reference.Points.Add(first);
                reference.Points.Add(new Point(last.X, first.Y * Math.Sqrt(first.X / last.X)));
                chart.Series.Add(reference);
            }
            chart.InvalidateVisual();
            double noise = live.Points.Count > 0 ? live.Points[live.Points.Count - 1].Y : 0;
            statistics.Children.Add(Ui.Row("Noise now", "median-filter estimate", Ui.Text(Ui.Number(noise, "F4"), Theme.TextSize, Theme.Text)));
            statistics.Children.Add(Ui.Row("Samples per pixel", Ui.Duration(document.LastElapsed), Ui.Text(Ui.Number(document.LastSpp, "F0"), Theme.TextSize, Theme.Text)));
            statistics.Children.Add(Ui.Row("Kept renders", "see Compare", Ui.Text(document.Records.Count.ToString(), Theme.TextSize, Theme.Text)));
        }

        private void RefreshInfo(RenderDocument document)
        {
            info.Children.Clear();
            if (document == null)
            {
                return;
            }
            SceneOutline outline = SceneOutline.Read(document.SceneText);
            int shapes = 0, lights = 0, materials = 0;
            foreach (OutlineItem item in outline.Items)
            {
                shapes += item.Kind == OutlineKind.Shape ? 1 : 0;
                lights += item.Kind == OutlineKind.Light ? 1 : 0;
                materials += item.Kind == OutlineKind.Material ? 1 : 0;
            }
            info.Children.Add(Ui.Row("File", document.SceneFile, Ui.Text("", Theme.TextSize, Theme.Text)));
            info.Children.Add(Ui.Row("Shapes", null, Ui.Text(shapes.ToString(), Theme.TextSize, Theme.Text)));
            info.Children.Add(Ui.Row("Lights", null, Ui.Text(lights.ToString(), Theme.TextSize, Theme.Text)));
            info.Children.Add(Ui.Row("Materials", null, Ui.Text(materials.ToString(), Theme.TextSize, Theme.Text)));
            info.Children.Add(Ui.Row("Image", null, Ui.Text(document.Width > 0 ? document.Width + " × " + document.Height : "not rendered yet", Theme.TextSize, Theme.Text)));
        }
    }
}
