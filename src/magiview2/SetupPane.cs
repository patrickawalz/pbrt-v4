// (not in pbrt-v4) magiview2/SetupPane.cs
//
// The Render setup pane at the left of the Render page: the integrator and its depth, the sampler and the seed, the techniques (each with
// the words of why it is off where it cannot be on), and the light transport. A change is made to the setup of the document; the render
// that is going on is not touched, and the pane says so with a button that restarts it with the changes.

using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace magiview2
{
    // SetupPane Definition
    public sealed class SetupPane : Border
    {
        private readonly MainWindow window;
        private readonly StackPanel stack = new StackPanel();
        private RenderDocument document;

        public SetupPane(MainWindow window)
        {
            this.window = window;
            Background = Theme.WithAlpha(Theme.PanelColor, 230);
            BorderBrush = Theme.Stroke;
            BorderThickness = new Thickness(0, 0, 1, 0);
            stack.Margin = new Thickness(12);
            Child = Ui.Scroll(stack);
        }

        public void Attach(RenderDocument document)
        {
            this.document = document;
            Rebuild();
        }

        public void Rebuild()
        {
            stack.Children.Clear();
            TextBlock title = Ui.Text("Render setup", 16, Theme.Text, FontWeights.SemiBold);
            title.Margin = new Thickness(2, 0, 0, 10);
            stack.Children.Add(title);
            if (document == null)
            {
                TextBlock empty = Ui.Text("Open a scene to set up its render.", Theme.TextSize, Theme.TextTertiary);
                empty.Margin = new Thickness(2, 4, 0, 0);
                stack.Children.Add(empty);
                return;
            }
            RenderSetup setup = document.Setup;
            List<string> warnings = setup.BiasWarnings();
            stack.Children.Add(Banner(warnings));
            stack.Children.Add(IntegratorCard(setup));
            stack.Children.Add(TechniquesCard(setup));
            stack.Children.Add(TransportCard(setup));
            bool changed = document.IsActive && document.RunSignature.Length > 0 && document.RunSignature != setup.Signature();
            if (changed)
            {
                FluentButton restart = new FluentButton("", "Restart with these changes", ButtonStyle.Accent);
                restart.Margin = new Thickness(0, 10, 0, 0);
                restart.Click += (object sender, EventArgs e) =>
                {
                    document.Stop();
                    document.Cleanup();
                    document.State = JobState.Idle;
                    window.StartRender();
                };
                stack.Children.Add(restart);
            }
            else
            {
                TextBlock note = Ui.Text("A change takes effect when the render is started again.", Theme.SmallSize, Theme.TextTertiary);
                note.Margin = new Thickness(2, 10, 0, 0);
                note.TextWrapping = TextWrapping.Wrap;
                stack.Children.Add(note);
            }
        }

        private UIElement Banner(List<string> warnings)
        {
            bool ok = warnings.Count == 0;
            Border banner = new Border();
            banner.CornerRadius = new CornerRadius(Theme.CardRadius);
            banner.Background = ok ? Theme.OkSoft : Theme.WithAlpha(Color.FromRgb(0xfc, 0xe1, 0x00), 40);
            banner.BorderBrush = ok ? Theme.WithAlpha(Theme.OkColor, 90) : Theme.WithAlpha(Color.FromRgb(0xfc, 0xe1, 0x00), 90);
            banner.BorderThickness = new Thickness(1);
            banner.Padding = new Thickness(10, 8, 10, 8);
            banner.Margin = new Thickness(0, 0, 0, 10);
            StackPanel row = Ui.Horizontal();
            row.Children.Add(Ui.Icon(ok ? "" : "", 14, ok ? Theme.Ok : Theme.Warning));
            TextBlock words = Ui.Text(ok ? "Unbiased: every enabled technique is unbiased" : string.Join("; ", warnings), Theme.TextSize, Theme.Text);
            words.TextWrapping = TextWrapping.Wrap;
            words.Margin = new Thickness(8, 0, 0, 0);
            words.MaxWidth = 250;
            row.Children.Add(words);
            banner.Child = row;
            return banner;
        }

        private UIElement IntegratorCard(RenderSetup setup)
        {
            StackPanel card = new StackPanel();
            card.Children.Add(Ui.CardTitle("Integrator"));
            List<string> names = new List<string>(RenderSetup.Integrators);
            if (!names.Contains(setup.Integrator))
            {
                names.Add(setup.Integrator);
            }
            Dropdown integrator = new Dropdown(names, names.IndexOf(setup.Integrator));
            integrator.SelectionChanged += (object sender, EventArgs e) =>
            {
                setup.Integrator = integrator.SelectedText;
                setup.Normalise();
                Changed();
            };
            card.Children.Add(Ui.Row("Integrator", null, integrator, 170));
            Stepper depth = new Stepper(1, 200, setup.MaxDepth);
            depth.ValueChanged += (object sender, EventArgs e) => { setup.MaxDepth = depth.Value; Changed(false); };
            card.Children.Add(Ui.Row("Max depth", null, depth, 120));
            List<string> samplers = new List<string>(RenderSetup.Samplers);
            if (!samplers.Contains(setup.Sampler))
            {
                samplers.Add(setup.Sampler);
            }
            Dropdown sampler = new Dropdown(samplers, samplers.IndexOf(setup.Sampler));
            sampler.SelectionChanged += (object sender, EventArgs e) => { setup.Sampler = sampler.SelectedText; Changed(false); };
            card.Children.Add(Ui.Row("Sampler", null, sampler, 170));
            Stepper seed = new Stepper(0, 99999999, document.Seed);
            seed.ValueChanged += (object sender, EventArgs e) => { document.Seed = seed.Value; setup.Seed = seed.Value; Changed(false); };
            card.Children.Add(Ui.Row("Seed", null, seed, 140));
            return Wrap(card);
        }

        private UIElement TechniquesCard(RenderSetup setup)
        {
            StackPanel card = new StackPanel();
            card.Children.Add(Ui.CardTitle("Techniques", Ui.Chip(setup.EnabledTechniqueCount + " on", Theme.TextSecondary, Theme.CardRaised)));
            card.Children.Add(TechniqueRow(setup, Technique.OnlineMis, "Online MIS", true, null));
            card.Children.Add(TechniqueRow(setup, Technique.Footprint, "Footprint", setup.Footprint, (bool on) => setup.Footprint = on));
            if (setup.Footprint)
            {
                FluentSlider scale = new FluentSlider(0.5, 50, setup.FootprintScale);
                TextBlock value = Ui.Text(Ui.Number(setup.FootprintScale, "F1"), Theme.SmallSize, Theme.TextSecondary);
                scale.ValueChanged += (object sender, EventArgs e) => { setup.FootprintScale = Math.Round(scale.Value * 2) / 2; value.Text = Ui.Number(setup.FootprintScale, "F1"); };
                scale.Released += (object sender, EventArgs e) => Changed(false);
                StackPanel slider = Ui.SliderRow("Footprint scale", scale, value);
                slider.Margin = new Thickness(0, 0, 0, 4);
                card.Children.Add(slider);
            }
            card.Children.Add(TechniqueRow(setup, Technique.ProxyTracing, "Proxy tracing", setup.ProxyTracing, (bool on) => setup.ProxyTracing = on));
            card.Children.Add(TechniqueRow(setup, Technique.SpecularManifoldSampling, "Specular manifold sampling", setup.Sms, (bool on) => setup.Sms = on));
            card.Children.Add(TechniqueRow(setup, Technique.SpecularNee, "Specular NEE (MNEE)", setup.SpecularNee, (bool on) => setup.SpecularNee = on));
            card.Children.Add(TechniqueRow(setup, Technique.NextNextEvent, "Next-next event (NNEE)", setup.Nnee, (bool on) => setup.Nnee = on));
            card.Children.Add(TechniqueRow(setup, Technique.SpecularScatteringNee, "Specular scattering NEE (SNEE)", setup.Snee, (bool on) => setup.Snee = on));
            Dropdown lines = new Dropdown(new string[] { "Off", "Area (point and line)", "Solid angle" }, Array.IndexOf(RenderSetup.LineModes, setup.LineSampling));
            lines.SelectionChanged += (object sender, EventArgs e) => { setup.LineSampling = RenderSetup.LineModes[lines.SelectedIndex]; Changed(false); };
            card.Children.Add(Ui.Row("Line sampling", "Lights and media", lines, 150));
            return Wrap(card);
        }

        private UIElement TransportCard(RenderSetup setup)
        {
            StackPanel card = new StackPanel();
            card.Children.Add(Ui.CardTitle("Light transport"));
            FluentToggle polarised = new FluentToggle();
            polarised.IsOn = setup.Polarised;
            polarised.Toggled += (object sender, EventArgs e) => { setup.Polarised = polarised.IsOn; Changed(false); };
            card.Children.Add(Ui.Row("Polarisation", "Stokes vectors and Mueller matrices", polarised));
            FluentToggle spectral = new FluentToggle();
            spectral.IsOn = true;
            spectral.Enabled = false;
            card.Children.Add(Ui.Row("Spectral", "Wavelengths, always on", spectral));
            FluentToggle regularise = new FluentToggle();
            regularise.IsOn = setup.Regularize;
            regularise.Toggled += (object sender, EventArgs e) => { setup.Regularize = regularise.IsOn; Changed(); };
            card.Children.Add(Ui.Row("Path regularisation", "Biased: it blurs sharp specular paths", regularise));
            return Wrap(card);
        }

        private UIElement TechniqueRow(RenderSetup setup, Technique technique, string name, bool isOn, Action<bool> set)
        {
            string reason;
            bool possible = setup.CanEnable(technique, out reason);
            FluentToggle toggle = new FluentToggle();
            toggle.IsOn = isOn || technique == Technique.OnlineMis;
            toggle.Enabled = technique != Technique.OnlineMis && (possible || isOn);
            toggle.Toggled += (object sender, EventArgs e) =>
            {
                set(toggle.IsOn);
                setup.Normalise();
                Changed();
            };
            string note = null;
            if (technique == Technique.OnlineMis)
            {
                note = "Always on";
            }
            else if (!possible && !isOn)
            {
                note = reason;
            }
            Grid row = Ui.Row(name, note, toggle);
            row.Opacity = possible || isOn || technique == Technique.OnlineMis ? 1 : 0.5;
            return row;
        }

        private static UIElement Wrap(UIElement content)
        {
            Border card = Ui.Card(content, 12);
            card.Margin = new Thickness(0, 0, 0, 10);
            return card;
        }

        // The setup was changed: the pane is made again (what is possible has changed) and the rest of the window is told
        private void Changed(bool rebuild = true)
        {
            document.Dirty = true;
            if (rebuild)
            {
                Rebuild();
            }
            window.NotifyDocument();
        }
    }
}
