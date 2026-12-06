// (not in pbrt-v4) magiview/HistogramPanel.cs
//
// The Histogram panel: how the values of the red, green and blue of the image shown (as it is displayed, after the exposure and the
// colours of the Light groups panel) are spread from black to white, with the spread of the brightness over them. A drop box chooses
// the channel (all three, one of them, or the brightness), and the mouse over the histogram shows the value under it and how many
// pixels have it. The panel holds no image: the window gives it the pixels each time the picture changes.

using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using controls;

namespace magiview
{
    // HistogramPanel Definition
    public sealed class HistogramPanel : Grid
    {
        // HistogramPanel Public Methods
        public HistogramPanel()
        {
            RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            MinHeight = 120;
            Background = Brushes.Transparent;
            ChoiceBox box = new ChoiceBox();
            box.Items.Add("RGB");
            box.Items.Add("Red");
            box.Items.Add("Green");
            box.Items.Add("Blue");
            box.Items.Add("Brightness");
            box.SelectedIndex = 0;
            box.HorizontalAlignment = HorizontalAlignment.Left;
            box.Margin = new Thickness(12, 10, 12, 0);
            box.SelectionChanged += (object sender, SelectionChangedEventArgs e) => { view.Channel = box.SelectedIndex; };
            SetRow(box, 0);
            Children.Add(box);
            view = new HistogramView();
            SetRow(view, 1);
            Children.Add(view);
        }

        // The histogram of the pixels (B, G, R, X for each pixel)
        public void SetPixels(byte[] bgra, int width, int height)
        {
            view.SetPixels(bgra, width, height);
        }

        // Nothing to show
        public void Clear()
        {
            view.Clear();
        }

        // HistogramPanel Private Members
        private readonly HistogramView view;

        // The drawing of the histogram, and the line and label of the mouse
        private sealed class HistogramView : FrameworkElement
        {
            public HistogramView()
            {
                SnapsToDevicePixels = true;
                // (0 is all three, 1 to 3 the red, green and blue, 4 the brightness)
                Channel = 0;
                hover = -1;
            }

            public int Channel
            {
                get { return channel; }
                set
                {
                    channel = value;
                    InvalidateVisual();
                }
            }

            // A large picture is sampled, with a step in x and in y, so that no more than about half a million pixels are counted
            public void SetPixels(byte[] bgra, int width, int height)
            {
                Array.Clear(bins[0], 0, Bins);
                Array.Clear(bins[1], 0, Bins);
                Array.Clear(bins[2], 0, Bins);
                Array.Clear(bins[3], 0, Bins);
                long[] red = bins[0];
                long[] green = bins[1];
                long[] blue = bins[2];
                long[] brightness = bins[3];
                int step = Math.Max(1, (int)Math.Sqrt((double)width * height / 500000.0));
                long counted = 0;
                for (int y = 0; y < height; y += step)
                {
                    int row = 4 * y * width;
                    for (int x = 0; x < width; x += step)
                    {
                        int at = row + 4 * x;
                        int b = bgra[at];
                        int g = bgra[at + 1];
                        int r = bgra[at + 2];
                        ++blue[b];
                        ++green[g];
                        ++red[r];
                        // (the weights of Rec. 709, in 1/256)
                        ++brightness[(54 * r + 183 * g + 19 * b) >> 8];
                        ++counted;
                    }
                }
                // (the pixels of the picture that the counted ones stand for)
                total = (double)width * height;
                sampled = counted;
                InvalidateVisual();
            }

            public void Clear()
            {
                for (int i = 0; i < bins.Length; ++i)
                {
                    Array.Clear(bins[i], 0, Bins);
                }
                total = 0;
                sampled = 0;
                InvalidateVisual();
            }

            protected override void OnMouseMove(MouseEventArgs e)
            {
                base.OnMouseMove(e);
                Rect area = Area();
                int bin = (int)Math.Floor((e.GetPosition(this).X - area.Left) / area.Width * Bins);
                hover = bin < 0 || bin >= Bins ? -1 : bin;
                InvalidateVisual();
            }

            protected override void OnMouseLeave(MouseEventArgs e)
            {
                base.OnMouseLeave(e);
                hover = -1;
                InvalidateVisual();
            }

            protected override void OnRender(DrawingContext context)
            {
                // (so that the mouse is over the whole of it)
                context.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, ActualWidth, ActualHeight));
                Rect area = Area();
                if (area.Width < 8 || area.Height < 8)
                {
                    return;
                }
                Pen grid = new Pen(DockTheme.CardLine, 1);
                grid.Freeze();
                for (int i = 0; i <= 4; ++i)
                {
                    double x = Math.Round(area.Left + area.Width * i / 4.0) + 0.5;
                    context.DrawLine(grid, new Point(x, area.Top), new Point(x, area.Bottom));
                }
                context.DrawLine(grid, new Point(area.Left, area.Bottom + 0.5), new Point(area.Right, area.Bottom + 0.5));
                // (the tallest bin that is not black or white, of the channels shown: a picture that has much of either would otherwise
                // be flat)
                double peak = 1;
                for (int c = 0; c < 4; ++c)
                {
                    if (Shown(c))
                    {
                        for (int i = 1; i < Bins - 1; ++i)
                        {
                            peak = Math.Max(peak, bins[c][i]);
                        }
                    }
                }
                if (channel == 0)
                {
                    Draw(context, area, bins[3], peak, Color.FromArgb(0x70, 0x60, 0x60, 0x60));
                }
                for (int c = 0; c < 4; ++c)
                {
                    if (c < 3 && Shown(c))
                    {
                        Draw(context, area, bins[c], peak, Color.FromArgb(channel == 0 ? (byte)0x78 : (byte)0xb0, Colours[c].R, Colours[c].G, Colours[c].B));
                    }
                    else if (c == 3 && channel == 4)
                    {
                        Draw(context, area, bins[3], peak, Color.FromArgb(0xb0, 0x60, 0x60, 0x60));
                    }
                }
                if (hover >= 0)
                {
                    DrawReadout(context, area);
                }
            }

            private Rect Area()
            {
                const double Margin = 12;
                return new Rect(Margin, Margin, Math.Max(0, ActualWidth - 2 * Margin), Math.Max(0, ActualHeight - 2 * Margin));
            }

            // Whether the channel (red, green, blue, brightness) is drawn with the choice that is made
            private bool Shown(int c)
            {
                return channel == 0 ? c < 3 : channel == c + 1;
            }

            private static void Draw(DrawingContext context, Rect area, long[] values, double peak, Color colour)
            {
                StreamGeometry shape = new StreamGeometry();
                using (StreamGeometryContext path = shape.Open())
                {
                    path.BeginFigure(new Point(area.Left, area.Bottom), true, true);
                    for (int i = 0; i < Bins; ++i)
                    {
                        double h = Math.Min(1, values[i] / peak) * area.Height;
                        double x0 = area.Left + area.Width * i / Bins;
                        double x1 = area.Left + area.Width * (i + 1) / Bins;
                        path.LineTo(new Point(x0, area.Bottom - h), false, false);
                        path.LineTo(new Point(x1, area.Bottom - h), false, false);
                    }
                    path.LineTo(new Point(area.Right, area.Bottom), false, false);
                }
                shape.Freeze();
                SolidColorBrush fill = new SolidColorBrush(colour);
                fill.Freeze();
                context.DrawGeometry(fill, null, shape);
            }

            // The line at the value under the mouse and a label next to it: the value, and the pixels that have it, of each channel shown
            private void DrawReadout(DrawingContext context, Rect area)
            {
                double x = Math.Round(area.Left + area.Width * (hover + 0.5) / Bins) + 0.5;
                Pen line = new Pen(DockTheme.TextDim, 1);
                line.Freeze();
                context.DrawLine(line, new Point(x, area.Top), new Point(x, area.Bottom));
                double dip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
                Typeface face = new Typeface("Segoe UI");
                double scale = sampled > 0 ? total / sampled : 0;
                FormattedText[] rows = new FormattedText[5];
                int count = 0;
                rows[count++] = Text("Value " + hover.ToString(CultureInfo.InvariantCulture), face, dip, DockTheme.Text, true);
                string[] names = new string[] { "Red", "Green", "Blue", "Brightness" };
                for (int c = 0; c < 4; ++c)
                {
                    if (Shown(c))
                    {
                        double pixels = bins[c][hover] * scale;
                        double percent = total > 0 ? 100 * pixels / total : 0;
                        string text = names[c] + "  " + Math.Round(pixels).ToString("N0", CultureInfo.InvariantCulture) + "  (" +
                                      percent.ToString("0.##", CultureInfo.InvariantCulture) + "%)";
                        rows[count++] = Text(text, face, dip, c < 3 ? new SolidColorBrush(Darker(Colours[c])) : DockTheme.Text, false);
                    }
                }
                double width = 0;
                double height = 0;
                for (int i = 0; i < count; ++i)
                {
                    width = Math.Max(width, rows[i].Width);
                    height += rows[i].Height;
                }
                const double Pad = 6;
                Rect box = new Rect(0, 0, width + 2 * Pad, height + 2 * Pad);
                // (at the right of the line, or at the left of it when there is no room)
                box.X = x + 10 + box.Width <= ActualWidth ? x + 10 : x - 10 - box.Width;
                box.Y = Math.Max(2, Math.Min(area.Top + 4, ActualHeight - box.Height - 2));
                Pen outline = new Pen(DockTheme.CardLine, 1);
                outline.Freeze();
                context.DrawRoundedRectangle(DockTheme.PanelSolid, outline, box, 3, 3);
                double y = box.Y + Pad;
                for (int i = 0; i < count; ++i)
                {
                    context.DrawText(rows[i], new Point(box.X + Pad, y));
                    y += rows[i].Height;
                }
            }

            private static FormattedText Text(string text, Typeface face, double dip, Brush brush, bool bold)
            {
                return new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                                         bold ? new Typeface(face.FontFamily, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal) : face, 12, brush, dip);
            }

            private static Color Darker(Color colour)
            {
                return Color.FromRgb((byte)(colour.R * 3 / 4), (byte)(colour.G * 3 / 4), (byte)(colour.B * 3 / 4));
            }

            private const int Bins = 256;
            private static readonly Color[] Colours = new Color[] { Color.FromRgb(0xe8, 0x30, 0x30), Color.FromRgb(0x20, 0xb0, 0x30), Color.FromRgb(0x30, 0x60, 0xf0) };
            // The counts of the red, green, blue and brightness
            private readonly long[][] bins = new long[][] { new long[Bins], new long[Bins], new long[Bins], new long[Bins] };
            private int channel;
            private int hover;
            private double total;
            private long sampled;
        }
    }
}
