// (not in pbrt-v4) magiview2/MaskView.cs
//
// The Mask page, for a render of the noise aware importance ("mlt" with progressivenoise): the importance mask is painted over the image with
// the brush, a selection (rectangle, ellipse, lasso, or the wand, which takes the pixels like the one that was clicked) is filled or cleared,
// the variance of the render is shown as an overlay, and the shares of the budget that go to the noise, the tail and the pilot are set. The
// mask is written to the render as it is painted, and the render takes it at the end of its next epoch.

using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using magiview;

namespace magiview2
{
    // MaskView Definition
    public sealed class MaskView : ViewBase
    {
        private readonly Viewport surface = new Viewport();
        private readonly StackPanel tools = new StackPanel();
        private readonly StackPanel side = new StackPanel();
        private readonly Grid emptyState = new Grid();
        private readonly Navigator navigator = new Navigator();
        private double brushValue = 1;
        private double brushHardness = 0.6;
        private double brushSpacing = 0.25;
        private double blend = 0.5;
        private double tolerance = 24;
        private bool contiguous = true;
        private bool square;
        private double fireflyBoost = 1;
        private int fireflyGrow = 1;
        private double pilotShare = 0.1;
        private double noiseShare = 0.6;
        private double tailShare = 0.3;
        private RenderDocument attached;
        private bool wasNoiseAware;
        private controls.SelectionShape shape = controls.SelectionShape.Rectangle;

        public MaskView(MainWindow owner) : base(owner)
        {
            ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(316) });
            ColumnDefinitions.Add(new ColumnDefinition());
            ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(328) });
            Border left = new Border();
            left.Background = Theme.WithAlpha(Theme.PanelColor, 230);
            left.BorderBrush = Theme.Stroke;
            left.BorderThickness = new Thickness(0, 0, 1, 0);
            tools.Margin = new Thickness(12);
            left.Child = Ui.Scroll(tools);
            Children.Add(left);
            Grid middle = new Grid();
            middle.Children.Add(surface);
            emptyState.HorizontalAlignment = HorizontalAlignment.Center;
            emptyState.VerticalAlignment = VerticalAlignment.Center;
            middle.Children.Add(emptyState);
            Grid.SetColumn(middle, 1);
            Children.Add(middle);
            Border right = new Border();
            right.Background = Theme.WithAlpha(Theme.PanelColor, 230);
            right.BorderBrush = Theme.Stroke;
            right.BorderThickness = new Thickness(1, 0, 0, 0);
            side.Margin = new Thickness(12);
            right.Child = Ui.Scroll(side);
            Grid.SetColumn(right, 2);
            Children.Add(right);
            Panes = PaneLayout.FromColumns(this, "mask", "Mask tools", "Importance");
            surface.BrushStroke += OnBrushStroke;
            surface.ImageClicked += OnImageClicked;
            surface.RegionChosen += (object sender, Rect region) => OnShapeChosen(region);
            navigator.Target = surface;
        }

        public override Viewport ActiveViewport
        {
            get { return surface; }
        }

        public override bool HasTools
        {
            get { return true; }
        }

        // The tool that the toolbar chose
        public override void UseTool(ViewTool tool)
        {
            surface.Tool = tool;
            surface.ToolChanged();
            BuildTools();
        }

        public override void Shown()
        {
            if (surface.Tool != ViewTool.Brush && surface.Tool != ViewTool.Wand && surface.Tool != ViewTool.Region)
            {
                surface.Tool = ViewTool.Brush;
                surface.ToolChanged();
            }
            Rebuild();
        }

        public override void DocumentChanged()
        {
            Rebuild();
        }

        public override void ImageChanged()
        {
            if (Owner.Pipeline.Bitmap != null)
            {
                surface.SetPicture(Owner.Pipeline.Bitmap);
                navigator.Picture = Owner.Pipeline.Bitmap;
                navigator.InvalidateVisual();
            }
            UpdateEnabled();
        }

        public override void Tick()
        {
            UpdateEnabled();
        }

        private RenderTab Tab
        {
            get { return Owner.Document != null ? Owner.Document.Tab : null; }
        }

        private bool NoiseAware
        {
            get { return Tab != null && Tab.NoiseAware; }
        }

        private void UpdateEnabled()
        {
            if (NoiseAware != wasNoiseAware || attached != Owner.Document)
            {
                Rebuild();
            }
        }

        private void Rebuild()
        {
            attached = Owner.Document;
            wasNoiseAware = NoiseAware;
            emptyState.Children.Clear();
            if (!NoiseAware)
            {
                StackPanel words = new StackPanel();
                words.Width = 380;
                TextBlock head = Ui.Text("The mask is for the noise aware render", 16, Theme.Text, FontWeights.SemiBold);
                head.TextAlignment = TextAlignment.Center;
                words.Children.Add(head);
                TextBlock body = Ui.Text("It steers the samples of an \"mlt\" render with \"progressivenoise\" to the parts of the image that are still noisy. The scene in this tab is not rendering with that integrator.", Theme.TextSize, Theme.TextSecondary);
                body.TextWrapping = TextWrapping.Wrap;
                body.TextAlignment = TextAlignment.Center;
                body.Margin = new Thickness(0, 8, 0, 0);
                words.Children.Add(body);
                Border card = Ui.Card(words, 20);
                emptyState.Children.Add(card);
            }
            surface.MaskPicture = Tab != null ? Tab.MaskOverlay : null;
            BuildTools();
            BuildSide();
            if (Owner.Pipeline.Bitmap != null)
            {
                surface.SetPicture(Owner.Pipeline.Bitmap);
            }
            surface.Refresh();
        }

        private void BuildTools()
        {
            tools.Children.Clear();
            bool enabled = NoiseAware;
            TextBlock title = Ui.Text("Mask", 16, Theme.Text, FontWeights.SemiBold);
            title.Margin = new Thickness(2, 0, 0, 10);
            tools.Children.Add(title);
            StackPanel toolRow = Ui.Horizontal();
            toolRow.Children.Add(ToolButton("", "Brush", ViewTool.Brush, enabled));
            toolRow.Children.Add(ToolButton("", "Wand", ViewTool.Wand, enabled));
            toolRow.Children.Add(ToolButton("", "Selection shape", ViewTool.Region, enabled));
            toolRow.Children.Add(ToolButton("", "Pan", ViewTool.Pan, true));
            tools.Children.Add(Card(toolRow));
            StackPanel brush = new StackPanel();
            brush.Children.Add(Ui.CardTitle("Brush"));
            brush.Children.Add(LabelledSlider("Size", 1, 200, surface.BrushRadius, "F0", (double value) => { surface.BrushRadius = value; }, enabled));
            brush.Children.Add(LabelledSlider("Value (0 erases)", 0, 1, brushValue, "F2", (double value) => { brushValue = value; }, enabled));
            brush.Children.Add(LabelledSlider("Hardness", 0, 1, brushHardness, "F2", (double value) => { brushHardness = value; }, enabled));
            brush.Children.Add(LabelledSlider("Spacing", 0.05, 1, brushSpacing, "F2", (double value) => { brushSpacing = value; }, enabled));
            FluentToggle squareToggle = new FluentToggle();
            squareToggle.IsOn = square;
            squareToggle.Enabled = enabled;
            squareToggle.Toggled += (object sender, EventArgs e) => { square = squareToggle.IsOn; };
            brush.Children.Add(Ui.Row("Square tip", null, squareToggle));
            tools.Children.Add(Card(brush));
            StackPanel selection = new StackPanel();
            selection.Children.Add(Ui.CardTitle("Selection"));
            Dropdown shapes = new Dropdown(new string[] { "Rectangle", "Ellipse", "Single row", "Single column" }, ShapeIndex());
            shapes.SelectionChanged += (object sender, EventArgs e) =>
            {
                controls.SelectionShape[] all = new controls.SelectionShape[] { controls.SelectionShape.Rectangle, controls.SelectionShape.Ellipse, controls.SelectionShape.SingleRow, controls.SelectionShape.SingleColumn };
                shape = all[shapes.SelectedIndex];
            };
            selection.Children.Add(Ui.Row("Shape", null, shapes, 150));
            selection.Children.Add(LabelledSlider("Wand tolerance", 0, 128, tolerance, "F0", (double value) => { tolerance = value; }, enabled));
            FluentToggle contiguousToggle = new FluentToggle();
            contiguousToggle.IsOn = contiguous;
            contiguousToggle.Toggled += (object sender, EventArgs e) => { contiguous = contiguousToggle.IsOn; };
            selection.Children.Add(Ui.Row("Contiguous", "Only pixels joined to the one clicked", contiguousToggle));
            StackPanel actions = Ui.Horizontal();
            actions.Margin = new Thickness(0, 6, 0, 0);
            actions.Children.Add(ActionButton("Fill", (RenderTab tab) => { tab.Mask.Fill(brushValue); }, enabled));
            actions.Children.Add(ActionButton("Invert", (RenderTab tab) => { tab.Mask.Invert(); }, enabled));
            actions.Children.Add(ActionButton("Clear", (RenderTab tab) => { tab.Mask.Clear(); }, enabled));
            selection.Children.Add(actions);
            tools.Children.Add(Card(selection));
            StackPanel sampling = new StackPanel();
            sampling.Children.Add(Ui.CardTitle("Sampling"));
            sampling.Children.Add(LabelledSlider("Mask blend", 0, 1, blend, "F2", (double value) => { blend = value; if (Tab != null) { Tab.SetMaskBlend(value); } }, enabled));
            tools.Children.Add(Card(sampling));
        }

        private void BuildSide()
        {
            side.Children.Clear();
            bool enabled = NoiseAware;
            StackPanel noise = new StackPanel();
            noise.Children.Add(Ui.CardTitle("Noise aware importance"));
            noise.Children.Add(LabelledSlider("Noise share", 0, 1, noiseShare, "F2", (double value) => { noiseShare = value; SendNoise(); }, enabled));
            noise.Children.Add(LabelledSlider("Tail share", 0, 1, tailShare, "F2", (double value) => { tailShare = value; SendNoise(); }, enabled));
            noise.Children.Add(LabelledSlider("Pilot share", 0, 1, pilotShare, "F2", (double value) => { pilotShare = value; SendNoise(); }, enabled));
            noise.Children.Add(LabelledSlider("Firefly boost", 0, 8, fireflyBoost, "F1", (double value) => { fireflyBoost = value; SendNoise(); }, enabled));
            noise.Children.Add(LabelledSlider("Firefly grow (pixels)", 0, 8, fireflyGrow, "F0", (double value) => { fireflyGrow = (int)Math.Round(value); SendNoise(); }, enabled));
            side.Children.Add(Card(noise));
            StackPanel overlay = new StackPanel();
            overlay.Children.Add(Ui.CardTitle("Overlay"));
            FluentToggle show = new FluentToggle();
            show.IsOn = surface.MaskPicture != null;
            show.Enabled = enabled;
            show.Toggled += (object sender, EventArgs e) => { surface.MaskPicture = show.IsOn && Tab != null ? Tab.MaskOverlay : null; surface.Refresh(); };
            overlay.Children.Add(Ui.Row("Show the mask", "Red where the importance is raised", show));
            overlay.Children.Add(LabelledSlider("Opacity", 0, 1, surface.MaskOpacity, "F2", (double value) => { surface.MaskOpacity = value; surface.Refresh(); }, enabled));
            ImagePipeline pipeline = Owner.Pipeline;
            ChannelGroup variance = pipeline.Find("mlt.variance");
            FluentButton showVariance = new FluentButton("", "Show variance", ButtonStyle.Standard, 28);
            showVariance.Enabled = variance != null;
            showVariance.Click += (object sender, EventArgs e) => { pipeline.ShownGroup = "mlt.variance"; pipeline.ShownComponent = -1; Owner.RefreshImage(); };
            overlay.Children.Add(showVariance);
            FluentButton showBeauty = new FluentButton("", "Show colour", ButtonStyle.Standard, 28);
            showBeauty.Margin = new Thickness(0, 6, 0, 0);
            showBeauty.Click += (object sender, EventArgs e) => { pipeline.ShownGroup = ""; pipeline.ShownComponent = -1; Owner.RefreshImage(); };
            overlay.Children.Add(showBeauty);
            side.Children.Add(Card(overlay));
            StackPanel nav = new StackPanel();
            nav.Children.Add(Ui.CardTitle("Navigator"));
            nav.Children.Add(navigator);
            side.Children.Add(Card(nav));
        }

        private int ShapeIndex()
        {
            switch (shape)
            {
            case controls.SelectionShape.Ellipse:
                return 1;
            case controls.SelectionShape.SingleRow:
                return 2;
            case controls.SelectionShape.SingleColumn:
                return 3;
            default:
                return 0;
            }
        }

        private UIElement ToolButton(string icon, string tip, ViewTool tool, bool enabled)
        {
            FluentButton button = new FluentButton(icon, null, ButtonStyle.Quiet, 36);
            button.ToolTip = tip;
            button.Selected = surface.Tool == tool;
            button.Enabled = enabled;
            button.Margin = new Thickness(0, 0, 4, 0);
            button.Click += (object sender, EventArgs e) => UseTool(tool);
            return button;
        }

        private UIElement ActionButton(string name, Action<RenderTab> act, bool enabled)
        {
            FluentButton button = new FluentButton(null, name, ButtonStyle.Standard, 28);
            button.Enabled = enabled;
            button.Margin = new Thickness(0, 0, 6, 0);
            button.Click += (object sender, EventArgs e) =>
            {
                RenderTab tab = Tab;
                if (tab != null && tab.EnsureMask(blend))
                {
                    act(tab);
                    Flush();
                }
            };
            return button;
        }

        private UIElement LabelledSlider(string name, double minimum, double maximum, double value, string format, Action<double> set, bool enabled)
        {
            FluentSlider slider = new FluentSlider(minimum, maximum, value);
            slider.Enabled = enabled;
            TextBlock text = Ui.Text(Ui.Number(value, format), Theme.SmallSize, Theme.TextSecondary);
            slider.ValueChanged += (object sender, EventArgs e) => { set(slider.Value); text.Text = Ui.Number(slider.Value, format); };
            return Ui.SliderRow(name, slider, text);
        }

        private static UIElement Card(UIElement content)
        {
            Border card = Ui.Card(content, 12);
            card.Margin = new Thickness(0, 0, 0, 10);
            return card;
        }

        private void SendNoise()
        {
            if (Tab != null)
            {
                Tab.SetNoiseSettings(fireflyBoost, fireflyGrow, pilotShare, noiseShare, tailShare);
            }
        }

        private void OnBrushStroke(object sender, BrushEventArgs e)
        {
            RenderTab tab = Tab;
            if (tab == null || !tab.EnsureMask(blend))
            {
                return;
            }
            tab.Mask.Stroke(e.From, e.To, e.First, surface.BrushRadius, brushValue, brushHardness, brushSpacing, square);
            Flush();
        }

        private void OnImageClicked(object sender, Point point)
        {
            RenderTab tab = Tab;
            ImagePipeline pipeline = Owner.Pipeline;
            if (tab == null || !tab.EnsureMask(blend) || pipeline.Pixels == null)
            {
                return;
            }
            controls.SelectionCombine combine = (System.Windows.Input.Keyboard.Modifiers & System.Windows.Input.ModifierKeys.Shift) != 0 ? controls.SelectionCombine.Add : ((System.Windows.Input.Keyboard.Modifiers & System.Windows.Input.ModifierKeys.Alt) != 0 ? controls.SelectionCombine.Subtract : controls.SelectionCombine.Replace);
            tab.Mask.SelectSimilar(pipeline.Pixels, pipeline.Width, pipeline.Height, point, (int)tolerance, contiguous, combine);
            surface.Refresh();
        }

        private void OnShapeChosen(Rect region)
        {
            RenderTab tab = Tab;
            if (tab == null || !tab.EnsureMask(blend))
            {
                return;
            }
            Point[] points;
            switch (shape)
            {
            case controls.SelectionShape.SingleRow:
                points = new Point[] { new Point(region.X, region.Y) };
                break;
            case controls.SelectionShape.SingleColumn:
                points = new Point[] { new Point(region.X, region.Y) };
                break;
            default:
                points = new Point[] { region.TopLeft, region.BottomRight };
                break;
            }
            tab.Mask.Select(shape, points, controls.SelectionCombine.Replace);
            surface.Region = null;
            surface.Refresh();
        }

        // What was painted goes to the render, and the overlay over the image is updated
        private void Flush()
        {
            RenderTab tab = Tab;
            if (tab == null || tab.Mask == null)
            {
                return;
            }
            int x, y, width, height;
            byte[] block;
            if (!tab.Mask.TakeChanges(out x, out y, out width, out height, out block))
            {
                return;
            }
            tab.WriteMask(block, x, y, width, height);
            if (tab.MaskOverlay == null)
            {
                tab.MaskOverlay = new WriteableBitmap(tab.Mask.Width, tab.Mask.Height, 96, 96, PixelFormats.Pbgra32, null);
                tab.Mask.DrawOverlay(tab.MaskOverlay, 0, 0, tab.Mask.Width, tab.Mask.Height, 1.0);
            }
            tab.Mask.DrawOverlay(tab.MaskOverlay, x, y, width, height, 1.0);
            surface.MaskPicture = tab.MaskOverlay;
            surface.Refresh();
        }
    }
}
