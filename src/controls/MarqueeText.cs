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

        // Pixels of the fade at each end of the text, while it moves
        public double FadeWidth { get; set; } = 32;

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
            arrangedWidth = arrange.Width;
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
                OpacityMask = null;
                return;
            }
            double travel = overflow / Speed;
            // (both ends of the text fade out, the left one only once the text has moved from it and the right one until the text has come to its end)
            double fade = Math.Min(FadeWidth / Math.Max(arrangedWidth, FadeWidth * 3), 0.45);
            double fadeTime = Math.Min(FadeWidth / Speed, travel);
            Color opaque = Color.FromArgb(255, 0, 0, 0);
            Color clear = Color.FromArgb(0, 0, 0, 0);
            GradientStop left = new GradientStop(opaque, 0);
            GradientStop right = new GradientStop(opaque, 1);
            LinearGradientBrush mask = new LinearGradientBrush();
            mask.StartPoint = new Point(0, 0);
            mask.EndPoint = new Point(1, 0);
            mask.GradientStops.Add(left);
            mask.GradientStops.Add(new GradientStop(opaque, fade));
            mask.GradientStops.Add(new GradientStop(opaque, 1 - fade));
            mask.GradientStops.Add(right);
            OpacityMask = mask;
            ColorAnimationUsingKeyFrames leftFade = new ColorAnimationUsingKeyFrames();
            leftFade.KeyFrames.Add(new DiscreteColorKeyFrame(opaque, KeyTime.FromTimeSpan(TimeSpan.Zero)));
            leftFade.KeyFrames.Add(new DiscreteColorKeyFrame(opaque, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(Pause))));
            leftFade.KeyFrames.Add(new LinearColorKeyFrame(clear, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(Pause + fadeTime))));
            leftFade.KeyFrames.Add(new LinearColorKeyFrame(clear, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(2 * Pause + travel))));
            leftFade.AutoReverse = true;
            leftFade.RepeatBehavior = RepeatBehavior.Forever;
            ColorAnimationUsingKeyFrames rightFade = new ColorAnimationUsingKeyFrames();
            rightFade.KeyFrames.Add(new DiscreteColorKeyFrame(clear, KeyTime.FromTimeSpan(TimeSpan.Zero)));
            rightFade.KeyFrames.Add(new DiscreteColorKeyFrame(clear, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(Pause))));
            rightFade.KeyFrames.Add(new LinearColorKeyFrame(clear, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(Pause + travel - fadeTime))));
            rightFade.KeyFrames.Add(new LinearColorKeyFrame(opaque, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(Pause + travel))));
            rightFade.KeyFrames.Add(new LinearColorKeyFrame(opaque, KeyTime.FromTimeSpan(TimeSpan.FromSeconds(2 * Pause + travel))));
            rightFade.AutoReverse = true;
            rightFade.RepeatBehavior = RepeatBehavior.Forever;
            left.BeginAnimation(GradientStop.ColorProperty, leftFade);
            right.BeginAnimation(GradientStop.ColorProperty, rightFade);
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
        private double arrangedWidth;
    }
}
