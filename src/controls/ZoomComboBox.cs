// (not in pbrt-v4) ZoomComboBox.cs
//
// The zoom of a ZoomPanel as a drop box with rounded corners (the zoom bar over the film and the Navigator have it): it shows the zoom
// as a percentage, and its list is Fit and the zoom levels of the ZoomPanel.

using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;

namespace controls
{
    // ZoomComboBox Definition
    public sealed class ZoomComboBox : ComboBox
    {
        // ZoomComboBox Public Methods
        public ZoomComboBox()
        {
            Template = (ControlTemplate)XamlReader.Parse(BoxXaml);
            ItemContainerStyle = (Style)XamlReader.Parse(ItemXaml);
            Height = 26;
            MinWidth = 78;
            Focusable = false;
            Items.Add("Fit");
            for (int i = 0; i < ZoomPanel.LevelCount; ++i)
            {
                Items.Add(ZoomText(ZoomPanel.Level(i)));
            }
            SelectionChanged += OnSelectionChanged;
        }

        // The ZoomPanel that the box shows the zoom of, and sets
        public ZoomPanel Panel
        {
            get { return panel; }
            set
            {
                if (panel != null)
                {
                    panel.ZoomFactorChanged -= OnZoomChanged;
                }
                panel = value;
                if (panel != null)
                {
                    panel.ZoomFactorChanged += OnZoomChanged;
                }
                ShowZoom();
            }
        }

        public override void OnApplyTemplate()
        {
            base.OnApplyTemplate();
            shown = GetTemplateChild("PART_Shown") as TextBlock;
            ShowZoom();
        }

        // ZoomComboBox Private Methods
        private static string ZoomText(double factor)
        {
            return (100 * factor).ToString("0.##", CultureInfo.InvariantCulture) + "%";
        }

        private void OnZoomChanged(object sender, EventArgs e)
        {
            ShowZoom();
        }

        private void ShowZoom()
        {
            if (shown != null && panel != null)
            {
                shown.Text = ZoomText(panel.ZoomFactor);
            }
        }

        // A choice in the list sets the zoom; the box then has nothing chosen, and shows the zoom
        private void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (choosing || SelectedIndex < 0)
            {
                return;
            }
            choosing = true;
            int index = SelectedIndex;
            SelectedIndex = -1;
            choosing = false;
            if (panel == null)
            {
                return;
            }
            if (index == 0)
            {
                panel.ZoomToFit();
            }
            else
            {
                panel.ZoomTo(ZoomPanel.Level(index - 1));
            }
            ShowZoom();
        }

        // ZoomComboBox Private Members
        private ZoomPanel panel;
        private TextBlock shown;
        private bool choosing;

        internal const string BoxXaml =
            "<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' xmlns:c='clr-namespace:controls;assembly=controls' TargetType='ComboBox'>" +
            "<Grid x:Name='root'>" +
            "<ToggleButton Focusable='False' ClickMode='Press' IsChecked='{Binding Path=IsDropDownOpen, Mode=TwoWay, RelativeSource={RelativeSource TemplatedParent}}'>" +
            "<ToggleButton.Template><ControlTemplate TargetType='ToggleButton'>" +
            "<Border x:Name='box' Background='#B3FFFFFF' BorderBrush='#66B4B6C4' BorderThickness='1' CornerRadius='1.5'/>" +
            "<ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'><Setter TargetName='box' Property='Background' Value='#D9FFFFFF'/></Trigger></ControlTemplate.Triggers>" +
            "</ControlTemplate></ToggleButton.Template></ToggleButton>" +
            "<c:InnerShadow CornerRadius='1.5'/>" +
            "<TextBlock x:Name='PART_Shown' Margin='9,0,24,0' VerticalAlignment='Center' IsHitTestVisible='False' Foreground='#1E1E1E'/>" +
            "<Path Data='M0,0 L4,4 L8,0' Stroke='#5A5A5A' StrokeThickness='1.4' HorizontalAlignment='Right' VerticalAlignment='Center' Margin='0,0,9,0' IsHitTestVisible='False'/>" +
            "<Popup x:Name='PART_Popup' Placement='Bottom' IsOpen='{TemplateBinding IsDropDownOpen}' AllowsTransparency='True' Focusable='False' PopupAnimation='Fade'>" +
            "<Border MinWidth='{Binding ElementName=root, Path=ActualWidth}' MaxHeight='{TemplateBinding MaxDropDownHeight}' Margin='0,2,10,10' Background='#F6F6F8' BorderBrush='#CCCEDB' BorderThickness='1' CornerRadius='1.5' SnapsToDevicePixels='True'>" +
            "<Border.Effect><DropShadowEffect BlurRadius='10' ShadowDepth='3' Opacity='0.3'/></Border.Effect>" +
            "<ScrollViewer VerticalScrollBarVisibility='Hidden' Margin='2'><ItemsPresenter KeyboardNavigation.DirectionalNavigation='Contained'/></ScrollViewer>" +
            "</Border></Popup></Grid></ControlTemplate>";

        internal const string ItemXaml =
            "<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='ComboBoxItem'>" +
            "<Setter Property='Foreground' Value='#1E1E1E'/>" +
            "<Setter Property='Padding' Value='8,4'/>" +
            "<Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ComboBoxItem'>" +
            "<Border x:Name='box' Background='Transparent' CornerRadius='1.5' Margin='1' Padding='{TemplateBinding Padding}'><ContentPresenter/></Border>" +
            "<ControlTemplate.Triggers><Trigger Property='IsHighlighted' Value='True'><Setter TargetName='box' Property='Background' Value='#C9DEF5'/></Trigger></ControlTemplate.Triggers>" +
            "</ControlTemplate></Setter.Value></Setter></Style>";
    }
}
