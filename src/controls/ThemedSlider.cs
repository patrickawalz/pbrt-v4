// (not in pbrt-v4) ThemedSlider.cs
//
// The slider of the windows: a thin grey track that is blue up to the thumb, and a round white thumb with a thin grey edge (the sliders of the mockups),
// in place of the boxed thumb and hairline track that WPF draws.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;

namespace controls
{
    // ThemedSlider Definition
    public static class ThemedSlider
    {
        // ThemedSlider Public Methods
        public static Slider Create(double minimum, double maximum, double value)
        {
            Slider slider = new Slider();
            slider.Minimum = minimum;
            slider.Maximum = maximum;
            slider.Value = value;
            slider.Height = 20;
            slider.VerticalAlignment = VerticalAlignment.Center;
            slider.Focusable = false;
            if (template == null)
            {
                template = (ControlTemplate)XamlReader.Parse(TemplateXaml);
            }
            slider.Template = template;
            return slider;
        }

        // A check box drawn as a rounded box that fills blue with a white tick when it is checked
        public static CheckBox Check(CheckBox box)
        {
            if (checkTemplate == null)
            {
                checkTemplate = (ControlTemplate)XamlReader.Parse(CheckXaml);
            }
            box.Template = checkTemplate;
            box.Focusable = false;
            return box;
        }

        // ThemedSlider Private Members
        private static ControlTemplate template, checkTemplate;

        private const string CheckXaml =
            "<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='CheckBox'>" +
            "<StackPanel Orientation='Horizontal' Background='Transparent'>" +
            "<Grid Width='18' Height='18' VerticalAlignment='Center'>" +
            "<Border x:Name='box' CornerRadius='3' BorderThickness='1' BorderBrush='#6e6e6e' Background='White'/>" +
            "<Path x:Name='tick' Data='M4.5,9.5 L7.5,12.5 L13.5,5.5' Stroke='White' StrokeThickness='1.8' StrokeStartLineCap='Round' StrokeEndLineCap='Round' StrokeLineJoin='Round' Visibility='Collapsed'/>" +
            "</Grid><ContentPresenter Margin='9,0,0,0' VerticalAlignment='Center' RecognizesAccessKey='True'/></StackPanel>" +
            "<ControlTemplate.Triggers><Trigger Property='IsChecked' Value='True'>" +
            "<Setter TargetName='box' Property='Background' Value='#0078d4'/><Setter TargetName='box' Property='BorderBrush' Value='#0078d4'/>" +
            "<Setter TargetName='tick' Property='Visibility' Value='Visible'/></Trigger></ControlTemplate.Triggers></ControlTemplate>";

        private const string TemplateXaml =
            "<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='Slider'>" +
            "<Grid Height='20' Background='Transparent' SnapsToDevicePixels='True'>" +
            "<Border Height='4' CornerRadius='2' Background='#c4c4cc' VerticalAlignment='Center' Margin='8,0,8,0'/>" +
            "<Track x:Name='PART_Track'>" +
            "<Track.DecreaseRepeatButton><RepeatButton Command='Slider.DecreaseLarge' Focusable='False'><RepeatButton.Template>" +
            "<ControlTemplate TargetType='RepeatButton'><Border Background='Transparent'><Border Height='4' CornerRadius='2,0,0,2' Background='#0078d4' VerticalAlignment='Center' Margin='8,0,0,0'/></Border></ControlTemplate>" +
            "</RepeatButton.Template></RepeatButton></Track.DecreaseRepeatButton>" +
            "<Track.IncreaseRepeatButton><RepeatButton Command='Slider.IncreaseLarge' Focusable='False'><RepeatButton.Template>" +
            "<ControlTemplate TargetType='RepeatButton'><Border Background='Transparent'/></ControlTemplate>" +
            "</RepeatButton.Template></RepeatButton></Track.IncreaseRepeatButton>" +
            "<Track.Thumb><Thumb Width='16' Height='16' Focusable='False'><Thumb.Template>" +
            "<ControlTemplate TargetType='Thumb'><Grid><Ellipse Width='16' Height='16' Fill='White' Stroke='#6e6e6e' StrokeThickness='1'/></Grid></ControlTemplate>" +
            "</Thumb.Template></Thumb></Track.Thumb>" +
            "</Track></Grid></ControlTemplate>";
    }
}
