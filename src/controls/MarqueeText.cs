// (not in pbrt-v4) MarqueeText.cs
//
// One line of text that shows all of itself in a narrow place by moving: when it is wider than the place it rolls to its end
// and back (bounces), and waits a moment at each end. Text that fits stays where it is.

using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace controls
{
    // MarqueeText Definition
    public sealed class MarqueeText : Border
    {
        // MarqueeText Public Methods
        public MarqueeText()
        {
            ClipToBounds = true;
            label = new TextBlock();
            label.VerticalAlignment = VerticalAlignment.Center;
            label.TextWrapping = TextWrapping.NoWrap;
            label.RenderTransform = shift;
            label.HorizontalAlignment = HorizontalAlignment.Left;
            Child = label;
        }

        public string Text
        {
            get { return label.Text; }
            set
            {
                value = value ?? "";
                if (label.Text != value)
                {
                    label.Text = value;
                    ToolTip = value;
                    Restart();
                }
            }
        }

        public Brush Foreground
        {
            get { return label.Foreground; }
            set { label.Foreground = value; }
        }

        // Pixels a second
        public double Speed { get; set; } = 45;

        // Seconds at each end
        public double Pause { get; set; } = 1.2;

        protected override Size MeasureOverride(Size constraint)
        {
            label.Measure(new Size(double.PositiveInfinity, constraint.Height));
            double width = double.IsInfinity(constraint.Width) ? label.DesiredSize.Width : Math.Min(label.DesiredSize.Width, constraint.Width);
            return new Size(width, label.DesiredSize.Height);
        }

        protected override Size ArrangeOverride(Size arrange)
        {
            label.Arrange(new Rect(0, 0, label.DesiredSize.Width, arrange.Height));
            double overflow = Math.Max(0, label.DesiredSize.Width - arrange.Width);
            if (Math.Abs(overflow - this.overflow) > 0.5)
            {
                this.overflow = overflow;
                Restart();
            }
            return arrange;
        }

        // MarqueeText Private Methods
        private void Restart()
        {
            shift.BeginAnimation(TranslateTransform.XProperty, null);
            shift.X = 0;
            if (overflow <= 0.5)
            {
                return;
            }
            double travel = overflow / Speed;
            DoubleAnimationUsingKeyFrames animation = new DoubleAnimationUsingKeyFrames();
            animation.KeyFrames.Add(new LinearDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(Pause))));
            animation.KeyFrames.Add(new LinearDoubleKeyFrame(-overflow - 4, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(Pause + travel))));
            animation.KeyFrames.Add(new LinearDoubleKeyFrame(-overflow - 4, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(2 * Pause + travel))));
            // (it goes back the same way it came)
            animation.AutoReverse = true;
            animation.RepeatBehavior = RepeatBehavior.Forever;
            shift.BeginAnimation(TranslateTransform.XProperty, animation);
        }

        // MarqueeText Private Members
        private readonly TextBlock label;
        private readonly TranslateTransform shift = new TranslateTransform();
        private double overflow;
    }
}
