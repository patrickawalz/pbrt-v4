// (not in pbrt-v4) controls/HoverFade.cs
//
// The colour of a tab or a button that moves to another colour in a short time, where the cursor comes onto it and goes from it, and
// not in one step. The colour is that of a brush of its own that the element has.

using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace controls
{
    // HoverFade Definition
    public static class HoverFade
    {
        // The brush that an element is given to be faded (it must not be one of those that are shared, as those of DockTheme are)
        public static SolidColorBrush Make(Brush colour)
        {
            return new SolidColorBrush(ColorOf(colour));
        }

        // The brush goes to the colour (of the brush) in a time that is short when it comes onto the colour (the cursor is on the element)
        // and a little longer when it leaves
        public static void To(SolidColorBrush brush, Brush colour, bool arriving)
        {
            Color target = ColorOf(colour);
            Color current = brush.Color;
            // (a colour with no alpha has no colour of its own: it fades in from, and out to, the colour that the other end has, so that
            // there is no grey between a colour and nothing)
            if (current.A == 0)
            {
                current = Color.FromArgb(0, target.R, target.G, target.B);
            }
            if (target.A == 0)
            {
                target = Color.FromArgb(0, current.R, current.G, current.B);
            }
            ColorAnimation animation = new ColorAnimation(current, target, TimeSpan.FromMilliseconds(arriving ? 90 : 170));
            animation.EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut };
            animation.FillBehavior = FillBehavior.HoldEnd;
            brush.BeginAnimation(SolidColorBrush.ColorProperty, animation);
        }

        // The colour at once, with no fade (the animation that is on the brush is taken off)
        public static void Set(SolidColorBrush brush, Brush colour)
        {
            brush.BeginAnimation(SolidColorBrush.ColorProperty, null);
            brush.Color = ColorOf(colour);
        }

        // HoverFade Private Methods
        private static Color ColorOf(Brush brush)
        {
            SolidColorBrush solid = brush as SolidColorBrush;
            return solid == null ? Colors.Transparent : solid.Color;
        }
    }
}
