// (not in pbrt-v4) ColourSlider.cs
//
// A slider with a rounded bar that shows the values that it goes through (black to red, or the colours of a black body from cool to warm)
// and the round white thumb with the thin grey edge of the sliders of the windows (see ThemedSlider).

using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;

namespace controls
{
    // ColourSlider Definition
    public sealed class ColourSlider : Slider
    {
        // ColourSlider Public Methods
        public ColourSlider(Brush bar)
        {
            this.bar = bar;
            Template = (ControlTemplate)XamlReader.Parse(xaml);
            Height = 20;
            Focusable = false;
            IsMoveToPointEnabled = true;
        }

        // The bar of a slider that has no colours to show: a light bar
        public static Brush Plain
        {
            get
            {
                SolidColorBrush brush = new SolidColorBrush(Color.FromArgb(0xb3, 0xff, 0xff, 0xff));
                brush.Freeze();
                return brush;
            }
        }

        // A bar from one colour to another
        public static Brush Between(Color from, Color to)
        {
            LinearGradientBrush brush = new LinearGradientBrush(from, to, 0);
            brush.Freeze();
            return brush;
        }

        // A bar of the colours that a list of values gives (the stops are spread evenly from the start to the end)
        public static Brush Through(Color[] colours)
        {
            LinearGradientBrush brush = new LinearGradientBrush();
            brush.StartPoint = new Point(0, 0.5);
            brush.EndPoint = new Point(1, 0.5);
            for (int i = 0; i < colours.Length; ++i)
            {
                brush.GradientStops.Add(new GradientStop(colours[i], (double)i / (colours.Length - 1)));
            }
            brush.Freeze();
            return brush;
        }

        public override void OnApplyTemplate()
        {
            base.OnApplyTemplate();
            Border border = GetTemplateChild("PART_Bar") as Border;
            if (border != null)
            {
                border.Background = bar;
            }
        }

        // ColourSlider Private Members
        private readonly Brush bar;

        private const string xaml =
            "<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' xmlns:c='clr-namespace:controls;assembly=controls' TargetType='Slider'>" +
            "<Grid Background='Transparent'>" +
            "<Border x:Name='PART_Bar' Height='6' Margin='6,0' VerticalAlignment='Center' CornerRadius='3' BorderBrush='#33000000' BorderThickness='1'/>" +
            "<c:InnerShadow Height='6' Margin='6,0' VerticalAlignment='Center' CornerRadius='3'/>" +
            "<Track x:Name='PART_Track'>" +
            "<Track.DecreaseRepeatButton><RepeatButton Command='Slider.DecreaseLarge' Focusable='False'><RepeatButton.Template><ControlTemplate TargetType='RepeatButton'><Border Background='Transparent'/></ControlTemplate></RepeatButton.Template></RepeatButton></Track.DecreaseRepeatButton>" +
            "<Track.Thumb><Thumb Width='12' Height='12' Focusable='False'><Thumb.Template><ControlTemplate TargetType='Thumb'><Grid>" +
            "<Ellipse Width='12' Height='12' Fill='White' Stroke='#6b6b73' StrokeThickness='1'/>" +
            "</Grid></ControlTemplate></Thumb.Template></Thumb></Track.Thumb>" +
            "<Track.IncreaseRepeatButton><RepeatButton Command='Slider.IncreaseLarge' Focusable='False'><RepeatButton.Template><ControlTemplate TargetType='RepeatButton'><Border Background='Transparent'/></ControlTemplate></RepeatButton.Template></RepeatButton></Track.IncreaseRepeatButton>" +
            "</Track></Grid></ControlTemplate>";
    }
}
