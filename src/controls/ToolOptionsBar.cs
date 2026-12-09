// (not in pbrt-v4) ToolOptionsBar.cs
//
// The options bar of the importance mask tools, in the manner of the options bar of Photoshop: a small window over the top of the film that changes with the
// tool. The selection tools have how a new selection joins the one there is (new, add, subtract, intersect) and what can be done with a selection (invert,
// deselect); the magic wand also has its tolerance and contiguity; the brush, the eraser and the paint bucket have the size, the hardness and the
// intensity, which are the sliders of the Brush window (the two are one: a change of either shows in the other). The bar is not shown for the view tools.
//
// The bar is held by a popup that is made like a menu, to have the acrylic, the round corners and the shadow of the menus of the application, but it does not close as a menu does
// (when the pointer clicks outside it, or the window loses the focus): it is open while a tool that has a bar is on and a film is shown, is put back in
// place when the window moves or changes its size, and is away while the application is not the one in use (it is a window of its own, and would stay over
// the windows of the other applications).

using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace controls
{
    // ToolOptionsBar Definition
    public sealed class ToolOptionsBar : Border
    {
        // ToolOptionsBar Public Methods
        public ToolOptionsBar(PaintOptionsBar options)
        {
            // (the bar is the content of a popup, which has the ground, the border and the corners; the content is 244 wide with 8 round it, its parts 6 apart)
            Padding = new Thickness(8);
            Width = 244;
            PanelKit.Style(this);

            StackPanel column = new StackPanel();
            title = new TextBlock();
            title.FontWeight = FontWeights.Medium;
            title.Height = 20;
            title.VerticalAlignment = VerticalAlignment.Center;
            column.Children.Add(title);

            // How a new selection joins the one there is: the buttons that Shift and Alt are the keys for, across the width of the bar
            combineSection = new Border();
            combineSection.Margin = new Thickness(0, 6, 0, 0);
            combineSection.BorderBrush = DockTheme.CardLine;
            combineSection.BorderThickness = new Thickness(1);
            combineSection.CornerRadius = new CornerRadius(4);
            combineSection.ClipToBounds = true;
            string[] names = { "New", "Add", "Subtract", "Intersect" };
            UniformGrid segmentRow = new UniformGrid();
            segmentRow.Columns = names.Length;
            combineButtons = new Border[names.Length];
            for (int i = 0; i < names.Length; ++i)
            {
                SelectionCombine combine = (SelectionCombine)i;
                Border segment = new Border();
                segment.Height = 24;
                segment.BorderBrush = DockTheme.CardLine;
                segment.BorderThickness = new Thickness(i > 0 ? 1 : 0, 0, 0, 0);
                segment.Background = Brushes.Transparent;
                segment.Child = new TextBlock { Text = names[i], HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                segment.ToolTip = ThemedToolTip.Create(names[i], i == 1 ? "Shift" : i == 2 ? "Alt" : i == 3 ? "Shift+Alt" : "", i == 0 ? "A new selection replaces the one there is." : i == 1 ? "Add to the selection." : i == 2 ? "Take away from the selection." : "Keep what the selection and the new shape share.");
                segment.MouseLeftButtonUp += (object sender, MouseButtonEventArgs e) =>
                {
                    Combine = combine;
                    e.Handled = true;
                };
                combineButtons[i] = segment;
                segmentRow.Children.Add(segment);
            }
            combineSection.Child = segmentRow;
            column.Children.Add(combineSection);

            // The magic wand
            wandSection = new StackPanel();
            toleranceSlider = SliderRow(wandSection, "Tolerance", 0, 255, options.ToleranceSlider.Value);
            Link(toleranceSlider, options.ToleranceSlider);
            CheckBox contiguous = new CheckBox();
            contiguous.Content = "Contiguous";
            ThemedSlider.Check(contiguous);
            contiguous.IsChecked = options.ContiguousBox.IsChecked;
            contiguous.Height = 24;
            contiguous.VerticalContentAlignment = VerticalAlignment.Center;
            contiguous.Margin = new Thickness(0, 6, 0, 0);
            contiguous.Checked += (object sender, RoutedEventArgs e) => options.ContiguousBox.IsChecked = true;
            contiguous.Unchecked += (object sender, RoutedEventArgs e) => options.ContiguousBox.IsChecked = false;
            options.ContiguousBox.Checked += (object sender, RoutedEventArgs e) => contiguous.IsChecked = true;
            options.ContiguousBox.Unchecked += (object sender, RoutedEventArgs e) => contiguous.IsChecked = false;
            wandSection.Children.Add(contiguous);
            column.Children.Add(wandSection);

            // The brush, the eraser and the paint bucket
            brushSection = new StackPanel();
            sizeGroup = new StackPanel();
            Slider size = SliderRow(sizeGroup, "Size", 1, 400, options.SizeSlider.Value);
            Link(size, options.SizeSlider);
            hardnessGroup = new StackPanel();
            Slider hardness = SliderRow(hardnessGroup, "Hardness", 0, 100, options.HardnessSlider.Value);
            Link(hardness, options.HardnessSlider);
            StackPanel intensityGroup = new StackPanel();
            Slider intensity = SliderRow(intensityGroup, "Intensity", 0, 100, options.IntensitySlider.Value);
            Link(intensity, options.IntensitySlider);
            brushSection.Children.Add(sizeGroup);
            brushSection.Children.Add(hardnessGroup);
            brushSection.Children.Add(intensityGroup);
            column.Children.Add(brushSection);

            // What can be done with the selection (at the left) and with the mask (at the right), under a line
            actions = new Border();
            actions.Margin = new Thickness(0, 6, 0, 0);
            actions.Padding = new Thickness(0, 6, 0, 0);
            actions.BorderBrush = DockTheme.CardLine;
            actions.BorderThickness = new Thickness(0, 1, 0, 0);
            DockPanel actionRow = new DockPanel();
            maskActions = new StackPanel();
            maskActions.Orientation = Orientation.Horizontal;
            DockPanel.SetDock(maskActions, Dock.Right);
            clear = Chip("Clear mask", "", "The whole image is black again.", () => Raise(ClearClicked));
            maskActions.Children.Add(clear);
            actionRow.Children.Add(maskActions);
            selectionActions = new StackPanel();
            selectionActions.Orientation = Orientation.Horizontal;
            invert = Chip("Invert", "Ctrl+Shift+I", "Select everything but the selection.", () => Raise(InvertClicked));
            deselect = Chip("Deselect", "Ctrl+D", "Take the selection away.", () => Raise(DeselectClicked));
            deselect.Margin = new Thickness(6, 0, 0, 0);
            selectionActions.Children.Add(invert);
            selectionActions.Children.Add(deselect);
            actionRow.Children.Add(selectionActions);
            actions.Child = actionRow;
            column.Children.Add(actions);

            Child = column;
            ShowCombine();
            SetContext(false, false);
            ShowTool(ZoomPanelMode.Move);
        }

        // The name of the shape of the selection tools (the title of the bar while one of them is on)
        public string SelectionName
        {
            get { return selectionName; }
            set { selectionName = value; }
        }

        // How a new selection joins the one there is (the keys Shift and Alt do the same for one selection)
        public SelectionCombine Combine
        {
            get { return combine; }
            set
            {
                combine = value;
                ShowCombine();
                if (CombineChanged != null)
                {
                    CombineChanged(this, EventArgs.Empty);
                }
            }
        }

        public event EventHandler CombineChanged, InvertClicked, DeselectClicked, FillClicked, ClearClicked;

        // The bar follows the tool: what it has is what the tool has, and the view tools have no bar
        public void ShowTool(ZoomPanelMode mode)
        {
            bool selecting = mode == ZoomPanelMode.Select || mode == ZoomPanelMode.Wand;
            bool painting = mode == ZoomPanelMode.Paint || mode == ZoomPanelMode.Erase || mode == ZoomPanelMode.Bucket;
            title.Text = mode == ZoomPanelMode.Select ? selectionName : mode == ZoomPanelMode.Wand ? "Magic wand" : mode == ZoomPanelMode.Paint ? "Brush" : mode == ZoomPanelMode.Erase ? "Eraser" : mode == ZoomPanelMode.Bucket ? "Paint bucket" : "";
            combineSection.Visibility = selecting ? Visibility.Visible : Visibility.Collapsed;
            wandSection.Visibility = mode == ZoomPanelMode.Wand ? Visibility.Visible : Visibility.Collapsed;
            brushSection.Visibility = painting ? Visibility.Visible : Visibility.Collapsed;
            // (the bucket has no tip: the size and the hardness are of the brush and the eraser)
            sizeGroup.Visibility = mode == ZoomPanelMode.Bucket ? Visibility.Collapsed : Visibility.Visible;
            hardnessGroup.Visibility = mode == ZoomPanelMode.Bucket ? Visibility.Collapsed : Visibility.Visible;
            // (the shapes have invert and deselect; the mask is cleared from the wand and the tools that paint)
            bool clearing = mode == ZoomPanelMode.Wand || painting;
            selectionActions.Visibility = selecting ? Visibility.Visible : Visibility.Collapsed;
            maskActions.Visibility = clearing ? Visibility.Visible : Visibility.Collapsed;
            actions.Visibility = selecting || clearing ? Visibility.Visible : Visibility.Collapsed;
            toolVisible = selecting || painting;
            if (mode != shownMode)
            {
                // (another tool has its bar shown)
                dismissed = false;
                shownMode = mode;
            }
            ShowBar();
            // (the bar is another width for each tool, and is centred again once it has its new size)
            if (popup != null && popup.IsOpen)
            {
                Dispatcher.BeginInvoke(new Action(Reposition), System.Windows.Threading.DispatcherPriority.Loaded);
            }
        }

        // The bar is held by a popup that is placed over the middle of the film, near its top (the film is the element that the toolbar is over). It is not a
        // context menu: only one of those is open at a time, and the menu of the film and the flyouts of the tools would close the bar (and it them)
        public void Host(FrameworkElement film)
        {
            target = film;
            popup = new System.Windows.Controls.Primitives.Popup();
            popup.StaysOpen = true;
            popup.AllowsTransparency = false;
            popup.PlacementTarget = film;
            // (centred over the film, 8 under its top: the callback is asked for the place each time the popup is placed, with the size that it has then)
            popup.Placement = System.Windows.Controls.Primitives.PlacementMode.Custom;
            popup.CustomPopupPlacementCallback = (Size popupSize, Size targetSize, Point offset) => new System.Windows.Controls.Primitives.CustomPopupPlacement[]
            {
                new System.Windows.Controls.Primitives.CustomPopupPlacement(new Point((targetSize.Width - popupSize.Width) / 2, 8), System.Windows.Controls.Primitives.PopupPrimaryAxis.None)
            };
            // (what a menu has: the border of a hair, the corners of 8, 4 above and below, nearly clear on the acrylic and solid where there is none)
            frame = new Border();
            frame.Padding = new Thickness(0);
            frame.BorderBrush = new SolidColorBrush(Color.FromArgb(0x26, 0, 0, 0));
            frame.BorderThickness = new Thickness(1);
            frame.CornerRadius = new CornerRadius(8);
            frame.Background = DockTheme.Translucent ? new SolidColorBrush(Color.FromArgb(0x08, 0xff, 0xff, 0xff)) : DockTheme.PanelSolid;
            frame.Child = this;
            popup.Child = frame;
            popup.Closed += (object sender, EventArgs e) =>
            {
                if (OpenChanged != null)
                {
                    OpenChanged(this, EventArgs.Empty);
                }
            };
            popup.Opened += (object sender, EventArgs e) =>
            {
                if (OpenChanged != null)
                {
                    OpenChanged(this, EventArgs.Empty);
                }
                ThemedMenu.MakeAcrylic(frame, true);
                // (and again once the window has been shown, which is when the system takes the backdrop)
                Dispatcher.BeginInvoke(new Action(() => ThemedMenu.MakeAcrylic(frame, true)), System.Windows.Threading.DispatcherPriority.Loaded);
            };
            film.Loaded += (object sender, RoutedEventArgs e) =>
            {
                Window window = Window.GetWindow(film);
                if (window != null && !windowHooked)
                {
                    windowHooked = true;
                    window.LocationChanged += (object s, EventArgs a) => Reposition();
                    window.SizeChanged += (object s, SizeChangedEventArgs a) => Reposition();
                    window.StateChanged += (object s, EventArgs a) => ShowBar();
                }
                ShowBar();
            };
            film.IsVisibleChanged += (object sender, DependencyPropertyChangedEventArgs e) => ShowBar();
            film.SizeChanged += (object sender, SizeChangedEventArgs e) => Reposition();
            // (a popup is over every window of the application, the dialogs too: it is put away while one is shown, as the open and save dialogs, the message
            // boxes and the windows that are shown with ShowDialog all make the thread modal, and comes back when the last of them has gone)
            ComponentDispatcher.EnterThreadModal += (object sender, EventArgs e) =>
            {
                ++modalDepth;
                ShowBar();
            };
            ComponentDispatcher.LeaveThreadModal += (object sender, EventArgs e) =>
            {
                modalDepth = Math.Max(0, modalDepth - 1);
                ShowBar();
            };
            if (Application.Current != null)
            {
                Application.Current.Activated += (object sender, EventArgs e) =>
                {
                    appActive = true;
                    ShowBar();
                };
                Application.Current.Deactivated += (object sender, EventArgs e) =>
                {
                    appActive = false;
                    ShowBar();
                };
            }
            ShowBar();
        }

        // Whether the bar is open (it is a popup that is open while a tool with a bar is on), and raised when that changes
        public bool IsOpen
        {
            get { return popup != null && popup.IsOpen; }
        }

        public event EventHandler OpenChanged;

        // Whether the bar has been put away by a click on the button of the tool that is on (a click on it again brings it back, and so does another tool)
        public bool Dismissed
        {
            get { return dismissed; }
            set
            {
                dismissed = value;
                ShowBar();
            }
        }

        // Whether the bar may be shown at all (the film bars are there when a render is)
        public bool Hosted
        {
            get { return hosted; }
            set
            {
                hosted = value;
                ShowBar();
            }
        }

        // What the buttons are for: invert and deselect when there is a selection, clear when something is painted
        public void SetContext(bool selection, bool painted)
        {
            Enable(invert, selection);
            Enable(deselect, selection);
            Enable(clear, painted);
        }

        // ToolOptionsBar Private Methods
        // The popup is open while a tool with a bar is on, a film is shown, the application is in use and the window is not minimized
        private void ShowBar()
        {
            if (popup == null || target == null)
            {
                return;
            }
            Window window = Window.GetWindow(target);
            bool want = hosted && toolVisible && !dismissed && appActive && modalDepth == 0 && target.IsLoaded && target.IsVisible && (window == null || window.WindowState != WindowState.Minimized);
            if (popup.IsOpen != want)
            {
                popup.IsOpen = want;
            }
            if (want)
            {
                Dispatcher.BeginInvoke(new Action(Reposition), System.Windows.Threading.DispatcherPriority.Loaded);
            }
        }

        // A popup does not follow its window: it is placed again by changing its offset and putting it back
        private void Reposition()
        {
            if (popup != null && popup.IsOpen)
            {
                double offset = popup.HorizontalOffset;
                popup.HorizontalOffset = offset + 1;
                popup.HorizontalOffset = offset;
            }
        }

        private void ShowCombine()
        {
            for (int i = 0; i < combineButtons.Length; ++i)
            {
                combineButtons[i].Background = i == (int)combine ? DockTheme.Checked : Brushes.Transparent;
            }
        }

        // A row of 24: the name (64 wide), the slider and the value (26 wide, at the right), 6 under the one before it
        private static Slider SliderRow(Panel parent, string name, double minimum, double maximum, double value)
        {
            Grid row = new Grid();
            row.Height = 24;
            row.Margin = new Thickness(0, 6, 0, 0);
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(64) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(30) });
            TextBlock label = new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center, Foreground = DockTheme.TextDim };
            Slider slider = ThemedSlider.Create(minimum, maximum, value);
            slider.VerticalAlignment = VerticalAlignment.Center;
            slider.HorizontalAlignment = HorizontalAlignment.Stretch;
            Grid.SetColumn(slider, 1);
            TextBlock number = new TextBlock { Text = Math.Round(value).ToString(), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right, Foreground = DockTheme.TextDim };
            Grid.SetColumn(number, 2);
            slider.ValueChanged += (object sender, RoutedPropertyChangedEventArgs<double> e) => number.Text = Math.Round(slider.Value).ToString();
            row.Children.Add(label);
            row.Children.Add(slider);
            row.Children.Add(number);
            parent.Children.Add(row);
            return slider;
        }

        // Two sliders that are one: a change of either is made in the other
        private static void Link(Slider own, Slider other)
        {
            own.Value = other.Value;
            own.ValueChanged += (object sender, RoutedPropertyChangedEventArgs<double> e) =>
            {
                if (other.Value != own.Value)
                {
                    other.Value = own.Value;
                }
            };
            other.ValueChanged += (object sender, RoutedPropertyChangedEventArgs<double> e) =>
            {
                if (own.Value != other.Value)
                {
                    own.Value = other.Value;
                }
            };
        }

        // A button of the bar with a word on it: 24 high with 10 at each side of the word
        private Border Chip(string text, string key, string description, Action action)
        {
            Border chip = new Border();
            chip.Height = 24;
            chip.Padding = new Thickness(10, 0, 10, 0);
            chip.BorderBrush = DockTheme.CardLine;
            chip.BorderThickness = new Thickness(1);
            chip.CornerRadius = new CornerRadius(4);
            chip.Background = Brushes.Transparent;
            chip.Child = new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center };
            chip.ToolTip = ThemedToolTip.Create(text, key, description);
            chip.MouseEnter += (object sender, MouseEventArgs e) => chip.Background = DockTheme.ButtonHover;
            chip.MouseLeave += (object sender, MouseEventArgs e) => chip.Background = Brushes.Transparent;
            chip.MouseLeftButtonUp += (object sender, MouseButtonEventArgs e) =>
            {
                action();
                e.Handled = true;
            };
            return chip;
        }

        private static void Enable(Border chip, bool on)
        {
            chip.Opacity = on ? 1 : 0.4;
            chip.IsHitTestVisible = on;
        }

        private void Raise(EventHandler handler)
        {
            if (handler != null)
            {
                handler(this, EventArgs.Empty);
            }
        }

        // ToolOptionsBar Private Members
        private readonly TextBlock title;
        private readonly Border combineSection, actions;
        private readonly StackPanel wandSection, brushSection, sizeGroup, hardnessGroup, selectionActions, maskActions;
        private readonly Border[] combineButtons;
        private readonly Slider toleranceSlider;
        private readonly Border invert, deselect, clear;
        private SelectionCombine combine = SelectionCombine.Replace;
        private string selectionName = "Selection";
        private System.Windows.Controls.Primitives.Popup popup;
        private Border frame;
        private FrameworkElement target;
        private bool hosted = true, toolVisible, dismissed, appActive = true, windowHooked;
        private int modalDepth;
        private ZoomPanelMode shownMode = ZoomPanelMode.Move;
    }
}
