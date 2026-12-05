// (not in pbrt-v4) ColourSlider.cs
//
// A slider in the manner of those of the colour panels of Adobe Photoshop: a rounded bar that shows the values that it goes through
// (black to red, or the colours of a black body from cool to warm) and a ring on it that is moved.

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
            "<Border x:Name='PART_Bar' Height='10' Margin='8,0' VerticalAlignment='Center' CornerRadius='5' BorderBrush='#55000000' BorderThickness='1'/>" +
            "<c:InnerShadow Height='10' Margin='8,0' VerticalAlignment='Center' CornerRadius='5'/>" +
            "<Track x:Name='PART_Track'>" +
            "<Track.DecreaseRepeatButton><RepeatButton Command='Slider.DecreaseLarge' Focusable='False'><RepeatButton.Template><ControlTemplate TargetType='RepeatButton'><Border Background='Transparent'/></ControlTemplate></RepeatButton.Template></RepeatButton></Track.DecreaseRepeatButton>" +
            "<Track.Thumb><Thumb Width='16' Height='16' Focusable='False'><Thumb.Template><ControlTemplate TargetType='Thumb'><Grid>" +
            "<Ellipse Width='16' Height='16' Stroke='#80000000' StrokeThickness='1'/>" +
            "<Ellipse Width='13' Height='13' Stroke='White' StrokeThickness='2'/>" +
            "</Grid></ControlTemplate></Thumb.Template></Thumb></Track.Thumb>" +
            "<Track.IncreaseRepeatButton><RepeatButton Command='Slider.IncreaseLarge' Focusable='False'><RepeatButton.Template><ControlTemplate TargetType='RepeatButton'><Border Background='Transparent'/></ControlTemplate></RepeatButton.Template></RepeatButton></Track.IncreaseRepeatButton>" +
            "</Track></Grid></ControlTemplate>";
    }
}
