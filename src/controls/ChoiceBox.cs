// (not in pbrt-v4) controls/ChoiceBox.cs
//
// A drop box with the look of the zoom box (rounded corners, the inner shadow): it shows the choice that is made from its list, and
// is used with its Items and SelectedIndex as any ComboBox is.

using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;

namespace controls
{
    // ChoiceBox Definition
    public sealed class ChoiceBox : ComboBox
    {
        // ChoiceBox Public Methods
        public ChoiceBox()
        {
            Template = (ControlTemplate)XamlReader.Parse(ZoomComboBox.BoxXaml);
            ItemContainerStyle = (Style)XamlReader.Parse(ZoomComboBox.ItemXaml);
            Height = 26;
            MinWidth = 110;
            Focusable = false;
            SelectionChanged += (object sender, SelectionChangedEventArgs e) => ShowChoice();
        }

        public override void OnApplyTemplate()
        {
            base.OnApplyTemplate();
            shown = GetTemplateChild("PART_Shown") as TextBlock;
            ZoomComboBox.Place(GetTemplateChild("PART_Popup") as System.Windows.Controls.Primitives.Popup, this);
            ShowChoice();
        }

        // ChoiceBox Private Methods
        private void ShowChoice()
        {
            if (shown != null)
            {
                shown.Text = SelectedItem == null ? "" : SelectedItem.ToString();
            }
        }

        // ChoiceBox Private Members
        private TextBlock shown;
    }
}
