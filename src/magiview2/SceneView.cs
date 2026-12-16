// (not in pbrt-v4) magiview2/SceneView.cs
//
// The Scene page: what the scene file holds (the camera, the lights, the shapes with their materials, the materials) as a list that can be
// filtered, the image beside it, and the inspector at the right, where the parameters of the chosen statement are changed. The changes are
// made to the text of the scene that the render is given; Apply and restart renders it again, Revert goes back to the file.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace magiview2
{
    // SceneView Definition
    public sealed class SceneView : ViewBase
    {
        private readonly TextBox filter = new TextBox();
        private readonly StackPanel tree = new StackPanel();
        private readonly StackPanel inspector = new StackPanel();
        private readonly Viewport surface = new Viewport();
        private RenderDocument attached;
        private SceneOutline outline;
        private int selectedStatement = -1;

        public SceneView(MainWindow owner) : base(owner)
        {
            ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(316) });
            ColumnDefinitions.Add(new ColumnDefinition());
            ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(340) });
            Border left = new Border();
            left.Background = Theme.WithAlpha(Theme.PanelColor, 230);
            left.BorderBrush = Theme.Stroke;
            left.BorderThickness = new Thickness(0, 0, 1, 0);
            Grid leftGrid = new Grid();
            leftGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            leftGrid.RowDefinitions.Add(new RowDefinition());
            StackPanel head = new StackPanel();
            head.Margin = new Thickness(12, 12, 12, 6);
            filter.Height = 30;
            filter.Margin = new Thickness(0, 8, 0, 0);
            filter.Background = Theme.Card;
            filter.Foreground = Theme.Text;
            filter.CaretBrush = Theme.Text;
            filter.BorderBrush = Theme.Stroke;
            filter.Padding = new Thickness(8, 5, 8, 3);
            filter.ToolTip = "Filter the list";
            filter.TextChanged += (object sender, TextChangedEventArgs e) => BuildTree();
            head.Children.Add(filter);
            leftGrid.Children.Add(head);
            ScrollViewer scroll = Ui.Scroll(tree);
            tree.Margin = new Thickness(8, 0, 8, 8);
            Grid.SetRow(scroll, 1);
            leftGrid.Children.Add(scroll);
            left.Child = leftGrid;
            Children.Add(left);
            Grid.SetColumn(surface, 1);
            surface.ShowRulers = false;
            Children.Add(surface);
            Border right = new Border();
            right.Background = Theme.WithAlpha(Theme.PanelColor, 230);
            right.BorderBrush = Theme.Stroke;
            right.BorderThickness = new Thickness(1, 0, 0, 0);
            inspector.Margin = new Thickness(12);
            right.Child = Ui.Scroll(inspector);
            Grid.SetColumn(right, 2);
            Children.Add(right);
            Panes = PaneLayout.FromColumns(this, "scene", "Scene", "Inspector");
        }

        public override Viewport ActiveViewport
        {
            get { return surface; }
        }

        public override void Shown()
        {
            Reload();
        }

        public override void DocumentChanged()
        {
            if (Owner.Document != attached)
            {
                Reload();
            }
        }

        public override void ImageChanged()
        {
            if (Owner.Pipeline.Bitmap != null)
            {
                surface.SetPicture(Owner.Pipeline.Bitmap);
            }
        }

        private void Reload()
        {
            attached = Owner.Document;
            selectedStatement = -1;
            outline = attached == null ? null : SceneOutline.Read(attached.SceneText);
            BuildTree();
            BuildInspector();
            if (Owner.Pipeline.Bitmap != null)
            {
                surface.SetPicture(Owner.Pipeline.Bitmap);
            }
        }

        private void BuildTree()
        {
            tree.Children.Clear();
            if (outline == null)
            {
                tree.Children.Add(Ui.Text("Open a scene to see what it holds.", Theme.TextSize, Theme.TextTertiary));
                return;
            }
            string text = filter.Text.Trim().ToLowerInvariant();
            OutlineKind[] kinds = new OutlineKind[] { OutlineKind.Camera, OutlineKind.Light, OutlineKind.Shape, OutlineKind.Material };
            string[] titles = new string[] { "Camera", "Lights", "Shapes", "Materials" };
            string[] icons = new string[] { "", "", "", "" };
            for (int k = 0; k < kinds.Length; ++k)
            {
                List<OutlineItem> items = outline.Items.FindAll((OutlineItem item) => item.Kind == kinds[k] && (text.Length == 0 || item.Name.ToLowerInvariant().Contains(text) || item.Detail.ToLowerInvariant().Contains(text)));
                if (items.Count == 0)
                {
                    continue;
                }
                TextBlock header = Ui.Text(titles[k] + "  " + items.Count, Theme.SmallSize, Theme.TextTertiary, FontWeights.SemiBold);
                header.Margin = new Thickness(6, 10, 0, 4);
                tree.Children.Add(header);
                foreach (OutlineItem item in items)
                {
                    OutlineItem captured = item;
                    FluentButton button = new FluentButton(icons[k], item.Name + (item.Detail.Length > 0 ? "  ·  " + item.Detail : ""), ButtonStyle.Quiet, 30);
                    button.HorizontalAlignment = HorizontalAlignment.Stretch;
                    button.Selected = item.StatementIndex == selectedStatement;
                    button.Click += (object sender, EventArgs e) =>
                    {
                        selectedStatement = captured.StatementIndex;
                        BuildTree();
                        BuildInspector();
                    };
                    tree.Children.Add(button);
                }
            }
        }

        private void BuildInspector()
        {
            inspector.Children.Clear();
            TextBlock title = Ui.Text("Inspector", 16, Theme.Text, FontWeights.SemiBold);
            title.Margin = new Thickness(2, 0, 0, 10);
            inspector.Children.Add(title);
            if (outline == null || selectedStatement < 0)
            {
                inspector.Children.Add(Ui.Text("Choose something in the list.", Theme.TextSize, Theme.TextTertiary));
                AddButtons();
                return;
            }
            OutlineItem item = outline.Items.Find((OutlineItem candidate) => candidate.StatementIndex == selectedStatement);
            if (item == null)
            {
                return;
            }
            inspector.Children.Add(StatementCard(item.Name, item.Statement));
            if (item.Kind == OutlineKind.Shape && item.MaterialIndex >= 0)
            {
                SceneStatement material = outline.Statements[item.MaterialIndex];
                inspector.Children.Add(StatementCard("Material · " + material.Kind, material));
            }
            AddButtons();
        }

        private UIElement StatementCard(string title, SceneStatement statement)
        {
            StackPanel card = new StackPanel();
            card.Children.Add(Ui.CardTitle(title, Ui.Chip(statement.Directive + (statement.Kind.Length > 0 ? " " + statement.Kind : ""), Theme.TextSecondary, Theme.CardRaised)));
            if (statement.Parameters.Count == 0)
            {
                card.Children.Add(Ui.Text("No parameters", Theme.SmallSize, Theme.TextTertiary));
            }
            foreach (SceneParameter parameter in statement.Parameters)
            {
                card.Children.Add(ParameterRow(statement, parameter));
            }
            Border border = Ui.Card(card, 12);
            border.Margin = new Thickness(0, 0, 0, 10);
            return border;
        }

        private UIElement ParameterRow(SceneStatement statement, SceneParameter parameter)
        {
            string type = parameter.Type;
            if (type == "bool")
            {
                FluentToggle toggle = new FluentToggle();
                toggle.IsOn = parameter.Plain == "true";
                toggle.Toggled += (object sender, EventArgs e) => Edit(statement, parameter, toggle.IsOn ? "true" : "false");
                return Ui.Row(parameter.Name, null, toggle);
            }
            double number;
            if (type == "float" && double.TryParse(parameter.Plain, NumberStyles.Float, CultureInfo.InvariantCulture, out number))
            {
                bool unit = parameter.Name.Contains("roughness") || parameter.Name == "g" || parameter.Name == "reflectance" || parameter.Name == "metallic";
                double maximum = unit ? 1 : Math.Max(1, Math.Abs(number) * 4);
                FluentSlider slider = new FluentSlider(0, maximum, number);
                TextBlock value = Ui.Text(Ui.Number(number, "0.###"), Theme.SmallSize, Theme.TextSecondary);
                slider.ValueChanged += (object sender, EventArgs e) => { value.Text = Ui.Number(slider.Value, "0.###"); };
                slider.Released += (object sender, EventArgs e) => Edit(statement, parameter, Ui.Number(slider.Value, "0.####"));
                return Ui.SliderRow(parameter.Name, slider, value);
            }
            TextBox box = new TextBox();
            box.Text = parameter.Value.Trim();
            box.Height = 28;
            box.Background = Theme.CardRaised;
            box.Foreground = Theme.Text;
            box.CaretBrush = Theme.Text;
            box.BorderBrush = Theme.Stroke;
            box.Padding = new Thickness(6, 4, 6, 2);
            box.FontFamily = Theme.Mono;
            box.FontSize = 11;
            box.LostFocus += (object sender, RoutedEventArgs e) =>
            {
                if (box.Text.Trim() != parameter.Value.Trim() && box.Text.Trim().Length > 0)
                {
                    Edit(statement, parameter, box.Text.Trim());
                }
            };
            StackPanel row = new StackPanel();
            row.Margin = new Thickness(0, 4, 0, 4);
            row.Children.Add(Ui.Text(parameter.Name + "  ·  " + parameter.Type, Theme.SmallSize, Theme.TextSecondary));
            row.Children.Add(box);
            return row;
        }

        private void Edit(SceneStatement statement, SceneParameter parameter, string value)
        {
            RenderDocument document = Owner.Document;
            if (document == null)
            {
                return;
            }
            document.SceneText = SceneText.SetParameter(document.SceneText, statement, parameter.Type, parameter.Name, value);
            document.Dirty = true;
            outline = SceneOutline.Read(document.SceneText);
            BuildInspector();
        }

        private void AddButtons()
        {
            StackPanel row = Ui.Horizontal();
            row.Margin = new Thickness(0, 4, 0, 0);
            FluentButton apply = new FluentButton("", "Apply and restart", ButtonStyle.Accent);
            apply.Click += (object sender, EventArgs e) =>
            {
                RenderDocument document = Owner.Document;
                if (document == null)
                {
                    return;
                }
                document.Stop();
                document.Cleanup();
                document.State = JobState.Idle;
                document.Dirty = false;
                Owner.StartRender();
            };
            FluentButton revert = new FluentButton("", "Revert", ButtonStyle.Standard);
            revert.Margin = new Thickness(8, 0, 0, 0);
            revert.Click += (object sender, EventArgs e) =>
            {
                RenderDocument document = Owner.Document;
                if (document != null)
                {
                    document.SceneText = File.ReadAllText(document.SceneFile);
                    document.Dirty = false;
                    Reload();
                }
            };
            row.Children.Add(apply);
            row.Children.Add(revert);
            inspector.Children.Add(row);
        }
    }
}
