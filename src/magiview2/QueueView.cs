// (not in pbrt-v4) magiview2/QueueView.cs
//
// The Queue page: the renders of the open scenes as cards (running, paused, queued, done) with their progress, the gallery of the renders
// that were kept (each picture with its label bar under it: the setup, the samples per pixel, the seed and the render time), the details of
// the chosen job, and the history, from which two renders can be sent to Compare.

using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace magiview2
{
    // QueueView Definition
    public sealed class QueueView : ViewBase
    {
        private readonly StackPanel jobs = new StackPanel();
        private readonly WrapPanel gallery = new WrapPanel();
        private readonly StackPanel details = new StackPanel();
        private readonly StackPanel history = new StackPanel();
        private readonly HashSet<RunRecord> checkedRecords = new HashSet<RunRecord>();
        private int shownRecords = -1;
        private string jobKey = "";

        public QueueView(MainWindow owner) : base(owner)
        {
            ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(380) });
            ColumnDefinitions.Add(new ColumnDefinition());
            ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(340) });
            Border left = new Border();
            left.Background = Theme.WithAlpha(Theme.PanelColor, 230);
            left.BorderBrush = Theme.Stroke;
            left.BorderThickness = new Thickness(0, 0, 1, 0);
            StackPanel leftStack = new StackPanel();
            leftStack.Margin = new Thickness(12);
            leftStack.Children.Add(Ui.Text("Queue", 16, Theme.Text, FontWeights.SemiBold));
            jobs.Margin = new Thickness(0, 10, 0, 0);
            leftStack.Children.Add(jobs);
            left.Child = Ui.Scroll(leftStack);
            Children.Add(left);
            StackPanel middle = new StackPanel();
            middle.Margin = new Thickness(16);
            TextBlock galleryTitle = Ui.Text("Results", 16, Theme.Text, FontWeights.SemiBold);
            galleryTitle.Margin = new Thickness(0, 0, 0, 10);
            middle.Children.Add(galleryTitle);
            middle.Children.Add(gallery);
            ScrollViewer middleScroll = Ui.Scroll(middle);
            Grid.SetColumn(middleScroll, 1);
            Children.Add(middleScroll);
            Border right = new Border();
            right.Background = Theme.WithAlpha(Theme.PanelColor, 230);
            right.BorderBrush = Theme.Stroke;
            right.BorderThickness = new Thickness(1, 0, 0, 0);
            StackPanel rightStack = new StackPanel();
            rightStack.Margin = new Thickness(12);
            Border detailsCard = Ui.Card(details, 12);
            detailsCard.Margin = new Thickness(0, 0, 0, 10);
            rightStack.Children.Add(detailsCard);
            Border historyCard = Ui.Card(history, 12);
            rightStack.Children.Add(historyCard);
            right.Child = Ui.Scroll(rightStack);
            Grid.SetColumn(right, 2);
            Children.Add(right);
        }

        public override void Shown()
        {
            shownRecords = -1;
            jobKey = "";
            Tick();
        }

        public override void DocumentChanged()
        {
            jobKey = "";
            Tick();
        }

        public override void Tick()
        {
            Workspace workspace = Owner.Workspace;
            string key = "";
            foreach (RenderDocument document in workspace.Documents)
            {
                key += document.Name + document.State + Math.Floor(document.LastSpp) + document.Priority + ";";
            }
            key += workspace.ActiveIndex;
            if (key != jobKey)
            {
                jobKey = key;
                BuildJobs();
                BuildDetails();
            }
            int records = 0;
            foreach (RenderDocument document in workspace.Documents)
            {
                records += document.Records.Count;
            }
            if (records != shownRecords)
            {
                shownRecords = records;
                BuildGallery();
                BuildHistory();
            }
        }

        private void BuildJobs()
        {
            jobs.Children.Clear();
            if (Owner.Workspace.Documents.Count == 0)
            {
                jobs.Children.Add(Ui.Text("No scenes are open.", Theme.TextSize, Theme.TextTertiary));
                return;
            }
            foreach (RenderDocument document in Owner.Workspace.Documents)
            {
                RenderDocument captured = document;
                StackPanel card = new StackPanel();
                Grid title = new Grid();
                title.ColumnDefinitions.Add(new ColumnDefinition());
                title.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                title.Children.Add(Ui.Text(document.Name, Theme.TitleSize, Theme.Text, FontWeights.SemiBold));
                Border state = Ui.Chip(document.StateWords, document.State == JobState.Running ? Theme.AccentText : Theme.TextSecondary, document.State == JobState.Running ? Theme.Accent : Theme.CardRaised);
                Grid.SetColumn(state, 1);
                title.Children.Add(state);
                card.Children.Add(title);
                card.Children.Add(Ui.Text(document.Setup.Summary() + " · seed " + document.Seed, Theme.SmallSize, Theme.TextTertiary));
                double fraction = 0;
                string eta = "";
                if (document.HaltSpp > 0)
                {
                    fraction = Math.Min(1, document.LastSpp / document.HaltSpp);
                    if (document.IsActive && document.LastSpp > 0)
                    {
                        eta = "about " + Ui.Duration(document.LastElapsed * (document.HaltSpp / document.LastSpp - 1)) + " left";
                    }
                }
                else if (document.HaltSeconds > 0)
                {
                    fraction = Math.Min(1, document.LastElapsed / document.HaltSeconds);
                    eta = document.IsActive ? Ui.Duration(Math.Max(0, document.HaltSeconds - document.LastElapsed)) + " left" : "";
                }
                else if (document.State == JobState.Done || document.State == JobState.Stopped)
                {
                    fraction = 1;
                }
                ProgressBar bar = new ProgressBar();
                bar.Height = 4;
                bar.Margin = new Thickness(0, 8, 0, 4);
                bar.Minimum = 0;
                bar.Maximum = 1;
                bar.Value = fraction;
                bar.Foreground = Theme.Accent;
                bar.Background = Theme.CardRaised;
                bar.BorderThickness = new Thickness(0);
                card.Children.Add(bar);
                card.Children.Add(Ui.Text(Ui.Number(document.LastSpp, "F0") + " spp · " + Ui.Duration(document.LastElapsed) + (eta.Length > 0 ? " · " + eta : ""), Theme.SmallSize, Theme.TextSecondary));
                StackPanel buttons = Ui.Horizontal();
                buttons.Margin = new Thickness(0, 8, 0, 0);
                if (document.IsActive)
                {
                    FluentButton pause = new FluentButton(document.State == JobState.Paused ? "" : "", document.State == JobState.Paused ? "Resume" : "Pause", ButtonStyle.Standard, 28);
                    pause.Click += (object sender, EventArgs e) => { if (captured.State == JobState.Paused) { captured.Resume(); } else { captured.Pause(); } };
                    FluentButton stop = new FluentButton("", "Stop", ButtonStyle.Standard, 28);
                    stop.Margin = new Thickness(6, 0, 0, 0);
                    stop.Click += (object sender, EventArgs e) => captured.Stop();
                    buttons.Children.Add(pause);
                    buttons.Children.Add(stop);
                }
                else
                {
                    FluentButton start = new FluentButton("", document.State == JobState.Queued ? "Queued" : "Render", ButtonStyle.Accent, 28);
                    start.Enabled = document.State != JobState.Queued;
                    start.Click += (object sender, EventArgs e) => { Owner.Activate(captured); Owner.StartRender(); };
                    buttons.Children.Add(start);
                }
                FluentButton open = new FluentButton("", "Open", ButtonStyle.Quiet, 28);
                open.Margin = new Thickness(6, 0, 0, 0);
                open.Click += (object sender, EventArgs e) => { Owner.Activate(captured); Owner.SetMode(WorkMode.Render); };
                buttons.Children.Add(open);
                card.Children.Add(buttons);
                Border border = Ui.Card(card, 12);
                border.Margin = new Thickness(0, 0, 0, 8);
                if (document == Owner.Document)
                {
                    border.BorderBrush = Theme.Accent;
                }
                jobs.Children.Add(border);
            }
        }

        private void BuildDetails()
        {
            details.Children.Clear();
            RenderDocument document = Owner.Document;
            details.Children.Add(Ui.CardTitle("Job details"));
            if (document == null)
            {
                details.Children.Add(Ui.Text("No scene is open.", Theme.SmallSize, Theme.TextTertiary));
                return;
            }
            details.Children.Add(Ui.Row("Scene", document.SceneFile, Ui.Text("", Theme.TextSize, Theme.Text)));
            details.Children.Add(Ui.Row("Run on", "A render uses every thread of this computer", Ui.Text("This computer", Theme.TextSize, Theme.TextSecondary)));
            Dropdown priority = new Dropdown(new string[] { "High", "Normal", "Low" }, Array.IndexOf(new string[] { "High", "Normal", "Low" }, document.Priority));
            priority.SelectionChanged += (object sender, EventArgs e) => { document.Priority = priority.SelectedText; };
            details.Children.Add(Ui.Row("Priority", "Which waiting render starts first", priority, 110));
            details.Children.Add(Ui.Row("Halt", null, Ui.Text(document.HaltWords.Replace("Halt at ", ""), Theme.TextSize, Theme.TextSecondary)));
        }

        private void BuildGallery()
        {
            gallery.Children.Clear();
            foreach (RenderDocument document in Owner.Workspace.Documents)
            {
                foreach (RunRecord record in document.Records)
                {
                    gallery.Children.Add(Thumbnail(record, 240));
                }
            }
            if (gallery.Children.Count == 0)
            {
                gallery.Children.Add(Ui.Text("Renders that end or are stopped are kept here.", Theme.TextSize, Theme.TextTertiary));
            }
        }

        private void BuildHistory()
        {
            history.Children.Clear();
            history.Children.Add(Ui.CardTitle("History"));
            List<RunRecord> all = new List<RunRecord>();
            foreach (RenderDocument document in Owner.Workspace.Documents)
            {
                all.AddRange(document.Records);
            }
            foreach (RunRecord record in all)
            {
                RunRecord captured = record;
                CheckBox box = new CheckBox();
                box.IsChecked = checkedRecords.Contains(record);
                box.Content = Ui.Text(record.Title + "  ·  " + record.SamplesLine + "  ·  " + Ui.Number(record.Seconds, "F1") + " s", Theme.SmallSize, Theme.TextSecondary);
                box.Margin = new Thickness(0, 3, 0, 3);
                box.Checked += (object sender, RoutedEventArgs e) => checkedRecords.Add(captured);
                box.Unchecked += (object sender, RoutedEventArgs e) => checkedRecords.Remove(captured);
                history.Children.Add(box);
            }
            if (all.Count == 0)
            {
                history.Children.Add(Ui.Text("No renders kept yet.", Theme.SmallSize, Theme.TextTertiary));
            }
            FluentButton compare = new FluentButton("", "Compare selected", ButtonStyle.Accent, 30);
            compare.Margin = new Thickness(0, 8, 0, 0);
            compare.Click += (object sender, EventArgs e) =>
            {
                CompareView view = Owner.View("compare") as CompareView;
                List<RunRecord> picked = new List<RunRecord>(checkedRecords);
                if (view != null && picked.Count >= 1)
                {
                    view.Choose(picked[0], picked.Count > 1 ? picked[1] : null);
                    Owner.SetMode(WorkMode.Compare);
                }
            };
            history.Children.Add(compare);
        }

        // The picture of a kept render with its label bar under it (the labels are whole whatever the size of the picture)
        public static UIElement Thumbnail(RunRecord record, double width)
        {
            StackPanel panel = new StackPanel();
            panel.Width = width;
            panel.Margin = new Thickness(0, 0, 12, 12);
            Image image = new Image();
            image.Source = Pictures.FromRgb(record.Rgb, record.Width, record.Height, 0);
            image.Stretch = Stretch.Uniform;
            image.Width = width;
            image.Height = width * record.Height / Math.Max(1, record.Width);
            Border frame = new Border();
            frame.CornerRadius = new CornerRadius(6, 6, 0, 0);
            frame.ClipToBounds = true;
            frame.Child = image;
            panel.Children.Add(frame);
            Border label = new Border();
            label.Background = Theme.Card;
            label.CornerRadius = new CornerRadius(0, 0, 6, 6);
            label.Padding = new Thickness(8, 6, 8, 6);
            StackPanel words = new StackPanel();
            TextBlock title = Ui.Text(record.Title, Theme.SmallSize, Theme.Text, FontWeights.SemiBold);
            title.TextWrapping = TextWrapping.Wrap;
            words.Children.Add(title);
            words.Children.Add(Ui.Text(record.SamplesLine, Theme.SmallSize, Theme.TextSecondary));
            words.Children.Add(Ui.Text(record.TimeLine + " · mean " + Ui.Number(record.Mean, "F4"), Theme.SmallSize, Theme.TextSecondary));
            label.Child = words;
            panel.Children.Add(label);
            return panel;
        }
    }

    // Pictures Definition: the pictures that are made from the floats of a kept render
    public static class Pictures
    {
        public static BitmapSource FromRgb(float[] rgb, int width, int height, double exposureStops)
        {
            byte[] bgra = ToBgra(rgb, width, height, exposureStops);
            WriteableBitmap bitmap = new WriteableBitmap(width, height, 96, 96, PixelFormats.Bgr32, null);
            bitmap.WritePixels(new Int32Rect(0, 0, width, height), bgra, 4 * width, 0);
            bitmap.Freeze();
            return bitmap;
        }

        public static byte[] ToBgra(float[] rgb, int width, int height, double exposureStops)
        {
            float scale = (float)Math.Pow(2, exposureStops);
            byte[] bgra = new byte[4 * width * height];
            for (int i = 0; i < width * height; ++i)
            {
                for (int c = 0; c < 3; ++c)
                {
                    float value = rgb[3 * i + c] * scale;
                    if (!float.IsFinite(value) || value < 0)
                    {
                        value = 0;
                    }
                    double encoded = value <= 0.0031308 ? 12.92 * value : 1.055 * Math.Pow(value, 1 / 2.4) - 0.055;
                    bgra[4 * i + 2 - c] = (byte)Math.Max(0, Math.Min(255, Math.Round(255 * encoded)));
                }
                bgra[4 * i + 3] = 255;
            }
            return bgra;
        }
    }
}
