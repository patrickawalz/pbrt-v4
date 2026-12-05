// (not in pbrt-v4) magiview/LayersPanel.cs
//
// The Layers panel, as Photoshop has it: a row for each layer of the image (the colour, each light group, the polarisation outputs,
// each other arbitrary output variable) with a small picture. The layer that is chosen is the one that the Channels panel shows the
// channels of, and the film shows the layer's first channel group until one of the channels is chosen. The panel holds no image: the
// window gives it the layers and the pictures.

using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using controls;

namespace magiview
{
    // LayersPanel Definition
    public sealed class LayersPanel : ListBox
    {
        // LayersPanel Public Methods
        public LayersPanel()
        {
            Background = DockTheme.Panel;
            BorderThickness = new Thickness(0);
            Foreground = DockTheme.Text;
            ScrollViewer.SetHorizontalScrollBarVisibility(this, ScrollBarVisibility.Disabled);
            SelectionChanged += OnSelectionChanged;
        }

        // Raised when another layer is chosen
        public event EventHandler LayerChosen;

        // The chosen layer, or null
        public ChannelLayer SelectedLayer
        {
            get { return selected >= 0 && selected < layers.Count ? layers[selected] : null; }
        }

        public int LayerCount
        {
            get { return layers.Count; }
        }

        public ChannelLayer Layer(int index)
        {
            return layers[index];
        }

        // Whether the panel has rows for exactly these layers (the titles and the number of groups are compared)
        public bool Has(IList<ChannelLayer> other)
        {
            if (other.Count != layers.Count)
            {
                return false;
            }
            for (int i = 0; i < other.Count; ++i)
            {
                if (other[i].Title != layers[i].Title || other[i].Groups.Count != layers[i].Groups.Count)
                {
                    return false;
                }
            }
            return true;
        }

        // Rows for the layers; the layer that was chosen is chosen again if there is one of the name, and otherwise the first
        public void SetLayers(IList<ChannelLayer> other)
        {
            string name = SelectedLayer != null ? SelectedLayer.Title : "RGB";
            layers = new List<ChannelLayer>(other);
            pictures.Clear();
            bitmaps.Clear();
            suppress = true;
            Items.Clear();
            int choose = 0;
            for (int i = 0; i < layers.Count; ++i)
            {
                DockPanel line = new DockPanel();
                line.Margin = new Thickness(0, 1, 0, 1);
                System.Windows.Controls.Image picture = new System.Windows.Controls.Image();
                picture.Width = 56;
                picture.Height = 36;
                picture.Stretch = Stretch.Uniform;
                RenderOptions.SetBitmapScalingMode(picture, BitmapScalingMode.HighQuality);
                DockPanel.SetDock(picture, Dock.Left);
                line.Children.Add(picture);
                TextBlock text = new TextBlock();
                text.Text = layers[i].Title;
                text.Margin = new Thickness(8, 0, 0, 0);
                text.VerticalAlignment = VerticalAlignment.Center;
                text.Foreground = DockTheme.Text;
                text.TextTrimming = TextTrimming.CharacterEllipsis;
                line.Children.Add(text);
                ListBoxItem item = new ListBoxItem();
                item.Content = line;
                Items.Add(item);
                pictures.Add(picture);
                bitmaps.Add(null);
                if (layers[i].Title == name)
                {
                    choose = i;
                }
            }
            suppress = false;
            if (layers.Count > 0)
            {
                SelectedIndex = choose;
                selected = choose;
            }
            else
            {
                selected = -1;
            }
        }

        // The small picture of a layer (B, G, R, 255 for each pixel)
        public void SetThumbnail(int index, int width, int height, byte[] bgra)
        {
            if (index < 0 || index >= pictures.Count)
            {
                return;
            }
            WriteableBitmap bitmap = bitmaps[index];
            if (bitmap == null || bitmap.PixelWidth != width || bitmap.PixelHeight != height)
            {
                bitmap = new WriteableBitmap(width, height, 96, 96, PixelFormats.Bgr32, null);
                bitmaps[index] = bitmap;
                pictures[index].Source = bitmap;
            }
            bitmap.WritePixels(new Int32Rect(0, 0, width, height), bgra, 4 * width, 0);
        }

        // LayersPanel Private Methods
        private void OnSelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (suppress)
            {
                return;
            }
            selected = SelectedIndex;
            if (LayerChosen != null)
            {
                LayerChosen(this, EventArgs.Empty);
            }
        }

        // LayersPanel Private Members
        private List<ChannelLayer> layers = new List<ChannelLayer>();
        private readonly List<System.Windows.Controls.Image> pictures = new List<System.Windows.Controls.Image>();
        private readonly List<WriteableBitmap> bitmaps = new List<WriteableBitmap>();
        private int selected = -1;
        private bool suppress;
    }
}
