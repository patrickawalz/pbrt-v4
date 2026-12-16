// (not in pbrt-v4) magiview2/OtherPages.cs
//
// The pages of the rail that are small: Farm (the machines that render: this computer, with the process of the render and its use of the
// threads and the memory) and Settings (the look, the update interval and the files that the program keeps).

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using magiview;

namespace magiview2
{
    // FarmView Definition
    public sealed class FarmView : ViewBase
    {
        private readonly StackPanel list = new StackPanel();

        public FarmView(MainWindow owner) : base(owner)
        {
            Background = Theme.Background;
            StackPanel page = new StackPanel();
            page.Margin = new Thickness(24);
            page.MaxWidth = 820;
            page.HorizontalAlignment = HorizontalAlignment.Left;
            page.Children.Add(Ui.Text("Farm", 20, Theme.Text, FontWeights.SemiBold));
            TextBlock note = Ui.Text("The machines that render the active scene. The render runs in its own process on this computer, on the threads set in the command bar.", Theme.TextSize, Theme.TextTertiary);
            note.TextWrapping = TextWrapping.Wrap;
            note.Margin = new Thickness(0, 4, 0, 16);
            page.Children.Add(note);
            page.Children.Add(Ui.Card(list, 16));
            Children.Add(page);
            DocumentChanged();
        }

        public override void DocumentChanged()
        {
            Tick();
        }

        public override void Tick()
        {
            list.Children.Clear();
            RenderDocument document = Owner.Document;
            list.Children.Add(Ui.CardTitle("This computer", Ui.Chip("local", Theme.AccentText, Theme.Accent)));
            list.Children.Add(Ui.Row("Processor", Environment.ProcessorCount + " logical processors", Ui.Text(Environment.MachineName, Theme.TextSize, Theme.TextSecondary)));
            if (document == null || document.Tab == null)
            {
                list.Children.Add(Ui.Row("Render process", "none running", Ui.Text("idle", Theme.TextSize, Theme.TextTertiary)));
            }
            else
            {
                list.Children.Add(Ui.Row("Render process", document.Name, Ui.Text(document.StateWords, Theme.TextSize, Theme.Text)));
                list.Children.Add(Ui.Row("Threads", "used by the render", Ui.Text(document.Tab.Threads + " of " + document.Threads, Theme.TextSize, Theme.Text)));
                list.Children.Add(Ui.Row("Memory", "working set of the render process", Ui.Text(Ui.Number(document.Tab.ProcessMemory, "F0") + " MB", Theme.TextSize, Theme.Text)));
                list.Children.Add(Ui.Row("Samples per pixel", Ui.Duration(document.LastElapsed) + " so far", Ui.Text(Ui.Number(document.LastSpp, "F0"), Theme.TextSize, Theme.Text)));
            }
        }
    }

    // SettingsView Definition
    public sealed class SettingsView : ViewBase
    {
        public SettingsView(MainWindow owner) : base(owner)
        {
            Background = Theme.Background;
            StackPanel page = new StackPanel();
            page.Margin = new Thickness(24);
            page.MaxWidth = 640;
            page.HorizontalAlignment = HorizontalAlignment.Left;
            page.Children.Add(Ui.Text("Settings", 20, Theme.Text, FontWeights.SemiBold));
            StackPanel card = new StackPanel();
            card.Children.Add(Ui.CardTitle("Appearance"));
            card.Children.Add(Ui.Row("Theme", "Follows the Windows setting for apps (" + (Theme.Dark ? "dark" : "light") + " now)", Ui.Text(Theme.Dark ? "Dark" : "Light", Theme.TextSize, Theme.TextSecondary)));
            card.Children.Add(Ui.Row("Backdrop", "Mica, as the system draws it behind the window", Ui.Text("Mica", Theme.TextSize, Theme.TextSecondary)));
            card.Margin = new Thickness(0, 16, 0, 0);
            page.Children.Add(Ui.Card(card, 16));
            StackPanel files = new StackPanel();
            files.Children.Add(Ui.CardTitle("Console"));
            FluentButton console = new FluentButton("", "Show the console window", ButtonStyle.Standard);
            console.HorizontalAlignment = HorizontalAlignment.Left;
            console.Click += (object sender, EventArgs e) => ConsoleWindow.Toggle();
            files.Children.Add(console);
            Border filesCard = Ui.Card(files, 16);
            filesCard.Margin = new Thickness(0, 12, 0, 0);
            page.Children.Add(filesCard);
            StackPanel keys = new StackPanel();
            keys.Children.Add(Ui.CardTitle("Keys"));
            string[][] table = new string[][]
            {
                new string[] { "Ctrl+K", "Search commands and settings" },
                new string[] { "Ctrl+O", "Open a scene" },
                new string[] { "Ctrl+S", "Save the image as PNG" },
                new string[] { "Space", "Render, pause or resume" },
                new string[] { "Ctrl+R", "Restart the render" },
                new string[] { "Ctrl+W", "Close the render" },
                new string[] { "Ctrl+0", "Fit the image to the viewport" },
                new string[] { "Ctrl+1", "Actual pixels (100%)" },
                new string[] { "Ctrl+=  Ctrl+-", "Zoom in, zoom out" },
                new string[] { "Wheel, middle button", "Zoom about the pointer in steps, move the image" },
                new string[] { "H  I  M  W  B", "Hand, Probe, Region, Wand, Brush" },
                new string[] { "Ctrl+B", "Show or hide the left pane" },
                new string[] { "Ctrl+Alt+B", "Show or hide the right pane" },
                new string[] { "Ctrl+J", "Show or hide the dock" },
                new string[] { "Tab", "Hide or show all panels" }
            };
            foreach (string[] line in table)
            {
                keys.Children.Add(Ui.Row(line[1], null, Ui.Text(line[0], Theme.TextSize, Theme.TextSecondary)));
            }
            Border keysCard = Ui.Card(keys, 16);
            keysCard.Margin = new Thickness(0, 12, 0, 0);
            page.Children.Add(keysCard);
            Children.Add(page);
        }
    }
}
