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
            FillList();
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
            Place(GetTemplateChild("PART_Popup") as System.Windows.Controls.Primitives.Popup, this);
            ShowZoom();
        }

        // The list opens below the box with a gap of twelve pixels between them (above it, with the same gap, where there is no room below),
        // and its card is centred on the box (it is as wide as the box, or wider where its entries need it). Where the card stands is read when the list has opened, and the
        // popup is moved by what is missing (the margin round the card, for its shadow, is not counted on)
        internal static void Place(System.Windows.Controls.Primitives.Popup popup, ComboBox box)
        {
            if (popup == null)
            {
                return;
            }
            // (all of the choices are made, so that the list is as high as they are, and no space is left under the last of them)
            VirtualizingPanel.SetIsVirtualizing(box, false);
            bool watching = false;
            popup.Opened += (object sender, EventArgs e) =>
            {
                popup.HorizontalOffset = 0;
                popup.VerticalOffset = 0;
                Border openedCard = popup.Child as Border;
                if (openedCard != null && !watching)
                {
                    // (the list is made again as it opens, so its size is settled after the popup is first placed: stand it again then)
                    watching = true;
                    openedCard.SizeChanged += (object cardSender, SizeChangedEventArgs cardArgs) =>
                    {
                        if (popup.IsOpen)
                        {
                            popup.Dispatcher.BeginInvoke(new Action(() => Align(popup, box, 0)), System.Windows.Threading.DispatcherPriority.Loaded);
                        }
                    };
                }
                if (openedCard != null)
                {
                    // (at least as wide as the box, and wider where the entries need it)
                    openedCard.MinWidth = box.ActualWidth;
                }
                popup.Dispatcher.BeginInvoke(new Action(() => Align(popup, box, 0)), System.Windows.Threading.DispatcherPriority.Loaded);
            };
        }

        private static void Align(System.Windows.Controls.Primitives.Popup popup, ComboBox box, int pass)
        {
            Border card = popup.Child as Border;
            PresentationSource source = PresentationSource.FromVisual(box);
            if (card == null || source == null || !popup.IsOpen)
            {
                return;
            }
            if (!card.IsLoaded || card.ActualWidth <= 0)
            {
                if (pass < 6)
                {
                    popup.Dispatcher.BeginInvoke(new Action(() => Align(popup, box, pass + 1)), System.Windows.Threading.DispatcherPriority.Loaded);
                }
                return;
            }
            System.Windows.Media.Matrix fromDevice = source.CompositionTarget.TransformFromDevice;
            // (what the margin of the card is, to be left out: the card is the border itself)
            Point cardTopLeft = fromDevice.Transform(card.PointToScreen(new Point(0, 0)));
            Point cardBottomRight = fromDevice.Transform(card.PointToScreen(new Point(card.ActualWidth, card.ActualHeight)));
            Point boxTopLeft = fromDevice.Transform(box.PointToScreen(new Point(0, 0)));
            Point boxBottomRight = fromDevice.Transform(box.PointToScreen(new Point(box.ActualWidth, box.ActualHeight)));
            bool above = (cardTopLeft.Y + cardBottomRight.Y) / 2 < (boxTopLeft.Y + boxBottomRight.Y) / 2;
            double wantedY = above ? boxTopLeft.Y - PopupGap - (cardBottomRight.Y - cardTopLeft.Y) : boxBottomRight.Y + PopupGap;
            double moveX = (boxTopLeft.X + boxBottomRight.X) / 2 - (cardTopLeft.X + cardBottomRight.X) / 2;
            double moveY = wantedY - cardTopLeft.Y;
            if (Math.Abs(moveX) < 0.5 && Math.Abs(moveY) < 0.5)
            {
                return;
            }
            popup.HorizontalOffset += moveX;
            popup.VerticalOffset += moveY;
            if (pass < 5)
            {
                popup.Dispatcher.BeginInvoke(new Action(() => Align(popup, box, pass + 1)), System.Windows.Threading.DispatcherPriority.Loaded);
            }
        }

        private const double PopupGap = 12;

        // The list is Fit and the zoom levels, scrolled to the level nearest the zoom now each time it opens
        protected override void OnDropDownOpened(EventArgs e)
        {
            FillList();
            base.OnDropDownOpened(e);
            Dispatcher.BeginInvoke(new Action(() =>
            {
                FrameworkElement item = ItemContainerGenerator.ContainerFromIndex(Math.Min(nearestLevel + 1, Items.Count - 1)) as FrameworkElement;
                if (item != null)
                {
                    item.BringIntoView();
                }
            }), System.Windows.Threading.DispatcherPriority.Loaded);
        }

        // ZoomComboBox Private Methods
        private void FillList()
        {
            int count = ZoomPanel.LevelCount;
            int nearest = 0;
            if (panel != null && panel.ZoomFactor > 0)
            {
                double best = double.MaxValue;
                for (int i = 0; i < count; ++i)
                {
                    double distance = Math.Abs(Math.Log(ZoomPanel.Level(i) / panel.ZoomFactor));
                    if (distance < best)
                    {
                        best = distance;
                        nearest = i;
                    }
                }
            }
            nearestLevel = nearest;
            choosing = true;
            Items.Clear();
            Items.Add("Fit");
            for (int i = 0; i < count; ++i)
            {
                Items.Add(ZoomText(ZoomPanel.Level(i)));
            }
            SelectedIndex = -1;
            choosing = false;
        }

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
        private int nearestLevel;

        // The drop box, as those of Visual Studio are: a light rounded box with a fine edge, a chevron at the right, a line of the accent
        // colour along its bottom while its list is open; the list is a rounded card with soft shadow, and its choices light in grey
        internal const string BoxXaml =
            "<ControlTemplate xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='ComboBox'>" +
            "<Grid x:Name='root'>" +
            "<ToggleButton x:Name='toggle' Focusable='False' ClickMode='Press' IsChecked='{Binding Path=IsDropDownOpen, Mode=TwoWay, RelativeSource={RelativeSource TemplatedParent}}'>" +
            "<ToggleButton.Template><ControlTemplate TargetType='ToggleButton'>" +
            "<Border x:Name='box' Background='#F2FFFFFF' BorderBrush='#FFD6D7DE' BorderThickness='1' CornerRadius='4' SnapsToDevicePixels='True'/>" +
            "<ControlTemplate.Triggers><Trigger Property='IsMouseOver' Value='True'>" +
            "<Setter TargetName='box' Property='Background' Value='#FFFFFFFF'/><Setter TargetName='box' Property='BorderBrush' Value='#FFC4C5CE'/>" +
            "</Trigger></ControlTemplate.Triggers>" +
            "</ControlTemplate></ToggleButton.Template></ToggleButton>" +
            "<Border x:Name='line' Height='2' VerticalAlignment='Bottom' CornerRadius='0,0,4,4' Background='#0078D4' Visibility='Collapsed' IsHitTestVisible='False'/>" +
            "<TextBlock x:Name='PART_Shown' Margin='10,0,28,0' VerticalAlignment='Center' IsHitTestVisible='False' Foreground='#1E1E1E'/>" +
            "<Path Data='M0,0 L4,4 L8,0' Stroke='#1E1E1E' StrokeThickness='1.4' HorizontalAlignment='Right' VerticalAlignment='Center' Margin='0,0,10,0' IsHitTestVisible='False'/>" +
            "<Popup x:Name='PART_Popup' Placement='Bottom' IsOpen='{TemplateBinding IsDropDownOpen}' AllowsTransparency='True' Focusable='False' PopupAnimation='Fade'>" +
            "<Border MinWidth='{Binding ElementName=root, Path=ActualWidth}' MaxHeight='340' Margin='12,4,12,14' Background='#FCFCFE' BorderBrush='#FFE0E1E7' BorderThickness='1' CornerRadius='8' SnapsToDevicePixels='True'>" +
            "<Border.Effect><DropShadowEffect BlurRadius='16' ShadowDepth='4' Direction='270' Opacity='0.2'/></Border.Effect>" +
            "<ScrollViewer VerticalScrollBarVisibility='Hidden' HorizontalScrollBarVisibility='Disabled' PanningMode='VerticalOnly' CanContentScroll='False' Margin='4,3,4,3'><ItemsPresenter KeyboardNavigation.DirectionalNavigation='Contained'/></ScrollViewer>" +
            "</Border></Popup>" +
            "</Grid>" +
            "<ControlTemplate.Triggers><Trigger Property='IsDropDownOpen' Value='True'><Setter TargetName='line' Property='Visibility' Value='Visible'/></Trigger></ControlTemplate.Triggers>" +
            "</ControlTemplate>";

        internal const string ItemXaml =
            "<Style xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml' TargetType='ComboBoxItem'>" +
            "<Setter Property='Foreground' Value='#1E1E1E'/>" +
            "<Setter Property='Padding' Value='14.5,5'/>" +
            "<Setter Property='Template'><Setter.Value><ControlTemplate TargetType='ComboBoxItem'>" +
            "<Border x:Name='box' Background='Transparent' CornerRadius='4' Margin='0' Padding='{TemplateBinding Padding}'><ContentPresenter/></Border>" +
            "<ControlTemplate.Triggers><Trigger Property='IsHighlighted' Value='True'><Setter TargetName='box' Property='Background' Value='#EDEDF1'/></Trigger></ControlTemplate.Triggers>" +
            "</ControlTemplate></Setter.Value></Setter></Style>";
    }
}
