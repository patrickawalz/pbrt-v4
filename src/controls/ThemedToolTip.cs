// (not in pbrt-v4) ThemedToolTip.cs
//
// The tooltip of the buttons of the film, compact as those of Office: the name of the tool with its key in a small keycap at the right, and under it one short
// line of what it does, in a frame of at most 230 with corners of 8.

using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;

namespace controls
{
    // ThemedToolTip Definition
    public static class ThemedToolTip
    {
        // ThemedToolTip Public Methods
        // The tooltip for a name, its key ("" for none) and a line of what it does ("" for none)
        public static ToolTip Create(string name, string key, string description)
        {
            ToolTip tip = new ToolTip();
            tip.Template = (ControlTemplate)XamlReader.Parse(TemplateXaml);
            tip.Background = DockTheme.PanelSolid;
            tip.HasDropShadow = false;
            tip.MaxWidth = 250;

            StackPanel content = new StackPanel();
            Grid top = new Grid();
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            TextBlock title = new TextBlock { Text = name, FontWeight = FontWeights.Medium, VerticalAlignment = VerticalAlignment.Center };
            top.Children.Add(title);
            if (!string.IsNullOrEmpty(key))
            {
                Border cap = new Border();
                cap.Margin = new Thickness(14, 0, 0, 0);
                cap.Padding = new Thickness(5, 0, 5, 0);
                cap.BorderBrush = DockTheme.CardLine;
                cap.BorderThickness = new Thickness(1);
                cap.CornerRadius = new CornerRadius(3);
                cap.Background = Brushes.White;
                cap.VerticalAlignment = VerticalAlignment.Center;
                cap.Child = new TextBlock { Text = key, FontSize = 11, Foreground = DockTheme.TextDim };
                Grid.SetColumn(cap, 1);
                top.Children.Add(cap);
            }
            content.Children.Add(top);
            if (!string.IsNullOrEmpty(description))
            {
                content.Children.Add(new TextBlock { Text = description, Margin = new Thickness(0, 3, 0, 0), TextWrapping = TextWrapping.Wrap, Foreground = DockTheme.TextDim });
            }
            PanelKit.Style(content);
            tip.Content = content;
            return tip;
        }

        // ThemedToolTip Private Members
        private const string TemplateXaml =
            "<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' TargetType='ToolTip'>" +
            "<Border CornerRadius='8' BorderThickness='1' BorderBrush='#D0D0D7' Background='{TemplateBinding Background}' Padding='9,6,9,6' SnapsToDevicePixels='True'>" +
            "<ContentPresenter/></Border></ControlTemplate>";
    }
}
