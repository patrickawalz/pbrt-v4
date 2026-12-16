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
        private bool showAdvanced;

        public SetupPane(MainWindow window)
        {
            this.window = window;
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
            if (setup.IsMlt)
            {
                stack.Children.Add(ChainsCard(setup));
            }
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
            card.Children.Add(Ui.Row("Integrator", setup.IsMlt ? "Markov chains over the paths of an estimator" : null, integrator, 170));
            if (setup.IsMlt)
            {
                List<string> estimators = new List<string>(RenderSetup.Estimators);
                Dropdown estimator = new Dropdown(estimators, Math.Max(0, estimators.IndexOf(setup.PathEstimator)));
                estimator.SelectionChanged += (object sender, EventArgs e) => { setup.PathEstimator = estimator.SelectedText; setup.Normalise(); Changed(); };
                card.Children.Add(Ui.Row("Path estimator", "The paths that the chains mutate", estimator, 170));
            }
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
            if (setup.IsMlt)
            {
                sampler.IsEnabled = false;
                sampler.Opacity = 0.5;
            }
            card.Children.Add(Ui.Row("Sampler", setup.IsMlt ? "The chains use their own random numbers" : null, sampler, 170));
            Stepper seed = new Stepper(0, 99999999, document.Seed);
            seed.ValueChanged += (object sender, EventArgs e) => { document.Seed = seed.Value; setup.Seed = seed.Value; Changed(false); };
            card.Children.Add(Ui.Row("Seed", null, seed, 140));
            return Wrap(card);
        }

        // The options of "mlt" and "jrlt": how long the chains run, how they mutate, and where they spend their samples
        private UIElement ChainsCard(RenderSetup setup)
        {
            StackPanel card = new StackPanel();
            card.Children.Add(Ui.CardTitle("Chains"));
            Stepper mutations = new Stepper(1, 1000000, setup.MutationsPerPixel, 10);
            mutations.ValueChanged += (object sender, EventArgs e) => { setup.MutationsPerPixel = mutations.Value; Changed(false); };
            card.Children.Add(Ui.Row("Mutations per pixel", "Per pass of the render", mutations, 140));
            FluentSlider large = new FluentSlider(0, 1, setup.LargeStepProbability);
            TextBlock largeValue = Ui.Text(Ui.Number(setup.LargeStepProbability, "F2"), Theme.SmallSize, Theme.TextSecondary);
            large.ValueChanged += (object sender, EventArgs e) => { setup.LargeStepProbability = Math.Round(large.Value * 100) / 100; largeValue.Text = Ui.Number(setup.LargeStepProbability, "F2"); };
            large.Released += (object sender, EventArgs e) => Changed(false);
            card.Children.Add(Ui.SliderRow("Large step probability", large, largeValue));
            List<string> importances = new List<string>(RenderSetup.Importances);
            Dropdown importance = new Dropdown(importances, Math.Max(0, importances.IndexOf(setup.Importance)));
            importance.SelectionChanged += (object sender, EventArgs e) => { setup.Importance = importance.SelectedText; setup.Normalise(); Changed(); };
            card.Children.Add(Ui.Row("Importance", ImportanceWords(setup.Importance), importance, 140));
            if (setup.Importance != "luminance")
            {
                FluentToggle progressive = new FluentToggle();
                progressive.IsOn = setup.ProgressiveNoise;
                progressive.Toggled += (object sender, EventArgs e) => { setup.ProgressiveNoise = progressive.IsOn; Changed(); };
                card.Children.Add(Ui.Row("Noise aware passes", "Needed for painting the importance on the Mask page", progressive));
                Stepper stages = new Stepper(2, 16, setup.Stages);
                stages.ValueChanged += (object sender, EventArgs e) => { setup.Stages = stages.Value; Changed(false); };
                card.Children.Add(Ui.Row("Stages", "Pilot, then stages that follow the noise", stages, 120));
            }
            Border line = Ui.Separator();
            card.Children.Add(line);
            TextBlock advanced = Ui.Text(showAdvanced ? "Fewer options" : "More options", Theme.TextSize, Theme.Accent);
            advanced.Cursor = System.Windows.Input.Cursors.Hand;
            advanced.MouseLeftButtonUp += (object sender, System.Windows.Input.MouseButtonEventArgs e) => { showAdvanced = !showAdvanced; Rebuild(); };
            card.Children.Add(advanced);
            if (showAdvanced)
            {
                FluentSlider sigma = new FluentSlider(0.001, 0.1, setup.Sigma);
                TextBlock sigmaValue = Ui.Text(Ui.Number(setup.Sigma, "F3"), Theme.SmallSize, Theme.TextSecondary);
                sigma.ValueChanged += (object sender, EventArgs e) => { setup.Sigma = Math.Round(sigma.Value * 1000) / 1000; sigmaValue.Text = Ui.Number(setup.Sigma, "F3"); };
                sigma.Released += (object sender, EventArgs e) => Changed(false);
                card.Children.Add(Ui.SliderRow("Small step size", sigma, sigmaValue));
                Stepper chains = new Stepper(1, 100000, setup.Chains, 100);
                chains.ValueChanged += (object sender, EventArgs e) => { setup.Chains = chains.Value; Changed(false); };
                card.Children.Add(Ui.Row("Chains", null, chains, 140));
                Stepper bootstrap = new Stepper(1000, 100000000, setup.BootstrapSamples, 10000);
                bootstrap.ValueChanged += (object sender, EventArgs e) => { setup.BootstrapSamples = bootstrap.Value; Changed(false); };
                card.Children.Add(Ui.Row("Bootstrap samples", "Where the chains start", bootstrap, 140));
                List<string> starts = new List<string>(RenderSetup.ChainStarts);
                Dropdown chainStarts = new Dropdown(starts, Math.Max(0, starts.IndexOf(setup.ChainStartsAt)));
                chainStarts.SelectionChanged += (object sender, EventArgs e) => { setup.ChainStartsAt = chainStarts.SelectedText; Changed(false); };
                card.Children.Add(Ui.Row("Chain starts", "Along a Hilbert curve, or drawn at random", chainStarts, 140));
                if (setup.Integrator == "jrlt")
                {
                    Stepper length = new Stepper(1, 100000, setup.ChainLength);
                    length.ValueChanged += (object sender, EventArgs e) => { setup.ChainLength = length.Value; Changed(false); };
                    card.Children.Add(Ui.Row("Chain length", "Small steps of a tour", length, 120));
                }
                if (setup.Importance != "luminance")
                {
                    List<string> variants = new List<string>(RenderSetup.NoiseVariants);
                    Dropdown variant = new Dropdown(variants, Math.Max(0, variants.IndexOf(setup.NoiseVariant)));
                    variant.SelectionChanged += (object sender, EventArgs e) => { setup.NoiseVariant = variant.SelectedText; Changed(false); };
                    card.Children.Add(Ui.Row("Noise variant", null, variant, 140));
                }
            }
            return Wrap(card);
        }

        private static string ImportanceWords(string importance)
        {
            switch (importance)
            {
            case "noise":
                return "Chains visit the pixels in proportion to their noise";
            case "multistage":
                return "Pilot, tail and noise stages in turn";
            case "mixture":
                return "A mixture of pilot, noise and tail";
            default:
                return "The brightness of the pixel (pbrt's)";
            }
        }

        private UIElement TechniquesCard(RenderSetup setup)
        {
            StackPanel card = new StackPanel();
            card.Children.Add(Ui.CardTitle("Techniques", Ui.Chip(setup.EnabledTechniqueCount + " on", Theme.TextSecondary, Theme.CardRaised)));
            if (!setup.IsMlt)
            {
                card.Children.Add(TechniqueRow(setup, Technique.OnlineMis, "Online MIS", true, null));
                card.Children.Add(TechniqueRow(setup, Technique.Footprint, "Footprint", setup.Footprint, (bool on) => setup.Footprint = on));
            }
            if (setup.Footprint && !setup.IsMlt)
            {
                FluentSlider scale = new FluentSlider(0.5, 50, setup.FootprintScale);
                TextBlock value = Ui.Text(Ui.Number(setup.FootprintScale, "F1"), Theme.SmallSize, Theme.TextSecondary);
                scale.ValueChanged += (object sender, EventArgs e) => { setup.FootprintScale = Math.Round(scale.Value * 2) / 2; value.Text = Ui.Number(setup.FootprintScale, "F1"); };
                scale.Released += (object sender, EventArgs e) => Changed(false);
                StackPanel slider = Ui.SliderRow("Footprint scale", scale, value);
                slider.Margin = new Thickness(0, 0, 0, 4);
                card.Children.Add(slider);
            }
            if (!setup.IsMlt)
            {
                card.Children.Add(TechniqueRow(setup, Technique.ProxyTracing, "Proxy tracing", setup.ProxyTracing, (bool on) => setup.ProxyTracing = on));
            }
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
