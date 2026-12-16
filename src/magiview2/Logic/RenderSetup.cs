// (not in pbrt-v4) magiview2/Logic/RenderSetup.cs
//
// The options of the integrator that the Render setup panel shows, read from the Integrator statement of a scene and written back to
// a copy of the scene (the render process reads a file; the copy is what it is given). The rules of which techniques go together are
// those the integrators enforce when they are made, so that the panel greys out what would be refused.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace magiview2
{
    public enum Technique
    {
        OnlineMis,
        Footprint,
        ProxyTracing,
        SpecularManifoldSampling,
        SpecularNee,
        NextNextEvent,
        SpecularScatteringNee,
        LineSampling
    }

    // RenderSetup Definition
    public sealed class RenderSetup
    {
        public static readonly string[] Integrators = new string[] { "integralbdpt", "integralvolpath", "mlt", "jrlt" };
        public static readonly string[] Estimators = new string[] { "bdpt", "integralbdpt", "volpath", "integralvolpath" };
        public static readonly string[] Importances = new string[] { "luminance", "noise", "multistage", "mixture" };
        public static readonly string[] NoiseVariants = new string[] { "mask", "baseline", "maskmax", "perceptual", "perceptuallog" };
        public static readonly string[] ChainStarts = new string[] { "hilbert", "random" };
        public static readonly string[] LineModes = new string[] { "none", "area", "solidangle" };

        public static readonly string[] Samplers = new string[] { "independent", "zsobol", "sobol", "paddedsobol", "halton", "pmj02bn", "stratified" };

        public string Integrator = "integralbdpt";
        public string Sampler = "independent";
        public int MaxDepth = 5;
        public bool Footprint;
        public double FootprintScale = 2;
        public bool ProxyTracing;
        public bool Sms;
        public bool SpecularNee;
        public bool Nnee;
        public bool Snee;
        public string LineSampling = "none";
        public bool Polarised = true;
        public bool Regularize;
        public int Seed;
        // The options of "mlt" and "jrlt" (the defaults of the integrator)
        public string PathEstimator = "bdpt";
        public int MutationsPerPixel = 100;
        public double LargeStepProbability = 0.3;
        public double Sigma = 0.01;
        public int Chains = 1000;
        public int BootstrapSamples = 100000;
        public int ChainLength = 16;
        public string Importance = "luminance";
        public int Stages = 4;
        public string NoiseVariant = "mask";
        public bool ProgressiveNoise;
        public string ChainStartsAt = "hilbert";
        // The part of the image that is rendered (x0, x1, y0, y1, each from 0 to 1), or null for all of it
        public double[] CropWindow;

        public bool IsBidirectional
        {
            get { return Integrator == "integralbdpt"; }
        }

        // The Markov chain integrators: they mutate the paths of an estimator (bdpt or volpath) instead of sampling them independently
        public bool IsMlt
        {
            get { return Integrator == "mlt" || Integrator == "jrlt"; }
        }

        // The step of the large mutations that the integrator has when the scene does not say
        public static double DefaultLargeStep(string integrator)
        {
            return integrator == "jrlt" ? 0.1 : 0.3;
        }

        public bool IsKnownIntegrator
        {
            get { return Array.IndexOf(Integrators, Integrator) >= 0; }
        }

        public RenderSetup Clone()
        {
            return (RenderSetup)MemberwiseClone();
        }

        // The setup the scene text asks for (the defaults of the integrators for what it does not say)
        public static RenderSetup FromScene(string text)
        {
            RenderSetup setup = new RenderSetup();
            List<SceneStatement> statements = SceneText.Parse(text);
            SceneStatement statement = SceneText.FirstOf(statements, "Integrator");
            if (statement == null)
            {
                return setup;
            }
            setup.Integrator = statement.Kind.Length > 0 ? statement.Kind : "volpath";
            setup.MaxDepth = ReadInt(statement, "maxdepth", 5);
            setup.Footprint = ReadBool(statement, "footprint", false);
            setup.FootprintScale = ReadDouble(statement, "footprintscale", 2);
            setup.ProxyTracing = ReadBool(statement, "proxytracing", false);
            setup.Sms = ReadBool(statement, "sms", false);
            setup.SpecularNee = ReadBool(statement, "specularnee", false);
            setup.Nnee = ReadBool(statement, "nnee", false);
            setup.Snee = ReadBool(statement, "snee", false);
            SceneParameter lines = statement.Find("linesampling");
            setup.LineSampling = lines != null ? lines.Plain : "none";
            setup.Polarised = ReadBool(statement, "polarised", true);
            setup.Regularize = ReadBool(statement, "regularize", false);
            SceneParameter estimator = statement.Find("pathestimator");
            setup.PathEstimator = estimator != null ? estimator.Plain : "bdpt";
            setup.MutationsPerPixel = ReadInt(statement, "mutationsperpixel", 100);
            setup.LargeStepProbability = ReadDouble(statement, "largestepprobability", DefaultLargeStep(setup.Integrator));
            setup.Sigma = ReadDouble(statement, "sigma", 0.01);
            setup.Chains = ReadInt(statement, "chains", 1000);
            setup.BootstrapSamples = ReadInt(statement, "bootstrapsamples", 100000);
            setup.ChainLength = ReadInt(statement, "chainlength", 16);
            SceneParameter importance = statement.Find("importance");
            setup.Importance = importance != null ? importance.Plain : "luminance";
            setup.Stages = ReadInt(statement, "stages", 4);
            SceneParameter variant = statement.Find("noisevariant");
            setup.NoiseVariant = variant != null ? variant.Plain : "mask";
            setup.ProgressiveNoise = ReadBool(statement, "progressivenoise", false);
            SceneParameter starts = statement.Find("chainstarts");
            setup.ChainStartsAt = starts != null ? starts.Plain : "hilbert";
            SceneStatement sampler = SceneText.FirstOf(statements, "Sampler");
            if (sampler != null && sampler.Kind.Length > 0)
            {
                setup.Sampler = sampler.Kind;
            }
            return setup;
        }

        // The text with the Integrator statement set to this setup (parameters that are at their defaults are left out, so that a scene that
        // asked for nothing stays as it was)
        public string Apply(string text)
        {
            List<SceneStatement> statements = SceneText.Parse(text);
            SceneStatement statement = SceneText.FirstOf(statements, "Integrator");
            if (statement == null)
            {
                return text;
            }
            if (statement.Kind != Integrator)
            {
                // (the name of the integrator is the first quoted word after the directive)
                int open = text.IndexOf('"', statement.Start);
                int close = open < 0 ? -1 : text.IndexOf('"', open + 1);
                if (open >= 0 && close > open)
                {
                    text = text.Substring(0, open + 1) + Integrator + text.Substring(close);
                }
            }
            text = Put(text, "Integrator", "integer", "maxdepth", MaxDepth.ToString(CultureInfo.InvariantCulture), true);
            text = Put(text, "Integrator", "bool", "footprint", Bool(Footprint), Footprint);
            text = Put(text, "Integrator", "float", "footprintscale", Number(FootprintScale), Footprint);
            text = Put(text, "Integrator", "bool", "proxytracing", Bool(ProxyTracing), ProxyTracing);
            text = Put(text, "Integrator", "bool", "sms", Bool(Sms), Sms);
            text = Put(text, "Integrator", "bool", "specularnee", Bool(SpecularNee), SpecularNee);
            text = Put(text, "Integrator", "bool", "nnee", Bool(Nnee), Nnee);
            text = Put(text, "Integrator", "bool", "snee", Bool(Snee), Snee);
            text = Put(text, "Integrator", "string", "linesampling", "\"" + LineSampling + "\"", LineSampling != "none");
            text = Put(text, "Integrator", "bool", "polarised", Bool(Polarised), !Polarised);
            text = Put(text, "Integrator", "bool", "regularize", Bool(Regularize), Regularize);
            // (the options of the chains are written for "mlt" and "jrlt" and taken out for the others, so that a scene that is moved from one to
            // the other does not carry parameters that the new one would report as unused)
            bool mlt = IsMlt;
            text = Put(text, "Integrator", "string", "pathestimator", Quote(PathEstimator), mlt && PathEstimator != "bdpt");
            text = Put(text, "Integrator", "integer", "mutationsperpixel", MutationsPerPixel.ToString(CultureInfo.InvariantCulture), mlt && MutationsPerPixel != 100);
            text = Put(text, "Integrator", "float", "largestepprobability", Number(LargeStepProbability), mlt && Math.Abs(LargeStepProbability - DefaultLargeStep(Integrator)) > 1e-9);
            text = Put(text, "Integrator", "float", "sigma", Number(Sigma), mlt && Math.Abs(Sigma - 0.01) > 1e-9);
            text = Put(text, "Integrator", "integer", "chains", Chains.ToString(CultureInfo.InvariantCulture), mlt && Chains != 1000);
            text = Put(text, "Integrator", "integer", "bootstrapsamples", BootstrapSamples.ToString(CultureInfo.InvariantCulture), mlt && BootstrapSamples != 100000);
            text = Put(text, "Integrator", "integer", "chainlength", ChainLength.ToString(CultureInfo.InvariantCulture), Integrator == "jrlt" && ChainLength != 16);
            text = Put(text, "Integrator", "string", "importance", Quote(Importance), mlt && Importance != "luminance");
            text = Put(text, "Integrator", "integer", "stages", Stages.ToString(CultureInfo.InvariantCulture), mlt && Importance != "luminance" && Stages != 4);
            text = Put(text, "Integrator", "string", "noisevariant", Quote(NoiseVariant), mlt && Importance != "luminance" && NoiseVariant != "mask");
            text = Put(text, "Integrator", "bool", "progressivenoise", Bool(ProgressiveNoise), mlt && ProgressiveNoise);
            text = Put(text, "Integrator", "string", "chainstarts", Quote(ChainStartsAt), mlt && ChainStartsAt != "hilbert");
            text = SetKind(text, "Sampler", Sampler);
            if (CropWindow != null)
            {
                string window = "[ " + Number(CropWindow[0]) + " " + Number(CropWindow[1]) + " " + Number(CropWindow[2]) + " " + Number(CropWindow[3]) + " ]";
                text = Put(text, "Film", "float", "cropwindow", window, true);
            }
            return text;
        }

        // Whether a technique can be turned on with the others as they are, and if it cannot, why (the words under its row)
        public bool CanEnable(Technique technique, out string reason)
        {
            reason = "";
            switch (technique)
            {
            case Technique.OnlineMis:
                reason = "Always on";
                return false;
            case Technique.Footprint:
                if (IsMlt)
                {
                    reason = "Not used by the chains";
                    return false;
                }
                if (!IsBidirectional)
                {
                    reason = "Bidirectional integrator only";
                    return false;
                }
                return true;
            case Technique.ProxyTracing:
                if (IsMlt)
                {
                    reason = "Not used by the chains";
                    return false;
                }
                if (!IsBidirectional)
                {
                    reason = "Bidirectional integrator only";
                    return false;
                }
                if (Footprint)
                {
                    reason = "Off while Footprint is on";
                    return false;
                }
                if (Sms)
                {
                    reason = "Off while manifold sampling is on";
                    return false;
                }
                return true;
            case Technique.SpecularManifoldSampling:
                if (Footprint)
                {
                    reason = "Off while Footprint is on";
                    return false;
                }
                if (ProxyTracing)
                {
                    reason = "Off while Proxy tracing is on";
                    return false;
                }
                return true;
            case Technique.SpecularNee:
                if (Footprint)
                {
                    reason = "Off while Footprint is on";
                    return false;
                }
                if (!Sms)
                {
                    reason = "Needs manifold sampling";
                    return false;
                }
                return true;
            case Technique.NextNextEvent:
            case Technique.SpecularScatteringNee:
                if (Footprint)
                {
                    reason = "Off while Footprint is on";
                    return false;
                }
                return true;
            default:
                return true;
            }
        }

        // The techniques that the setup has on that its rules say cannot be: switched off when another goes on
        public void Normalise()
        {
            string reason;
            if (Footprint)
            {
                ProxyTracing = false;
                Sms = false;
                SpecularNee = false;
                Nnee = false;
                Snee = false;
            }
            if (ProxyTracing)
            {
                Sms = false;
                SpecularNee = false;
            }
            if (!Sms)
            {
                SpecularNee = false;
            }
            if (!IsBidirectional)
            {
                Footprint = false;
                ProxyTracing = false;
            }
            if (IsMlt)
            {
                // (the chains read the largest step of their own default: a change of the integrator brings the default of the new one)
                ProgressiveNoise = ProgressiveNoise && Importance != "luminance";
                if (Array.IndexOf(Estimators, PathEstimator) < 0)
                {
                    PathEstimator = "bdpt";
                }
            }
            if (!CanEnable(Technique.LineSampling, out reason))
            {
                LineSampling = "none";
            }
        }

        // The words of what in the setup is not unbiased (empty: all of it is)
        public List<string> BiasWarnings()
        {
            List<string> warnings = new List<string>();
            if (Regularize)
            {
                warnings.Add("Path regularisation is on");
            }
            if (!IsKnownIntegrator)
            {
                warnings.Add("The integrator \"" + Integrator + "\" is not one of the unbiased ones listed here");
            }
            return warnings;
        }

        public int EnabledTechniqueCount
        {
            get
            {
                int count = 0;
                count += Footprint ? 1 : 0;
                count += ProxyTracing ? 1 : 0;
                count += Sms ? 1 : 0;
                count += SpecularNee ? 1 : 0;
                count += Nnee ? 1 : 0;
                count += Snee ? 1 : 0;
                count += LineSampling != "none" ? 1 : 0;
                return count;
            }
        }

        // A one-line account of the techniques, for the tab and the status bar
        public string Summary()
        {
            List<string> names = new List<string>();
            if (Footprint)
            {
                names.Add("footprint");
            }
            if (ProxyTracing)
            {
                names.Add("proxy");
            }
            if (Sms)
            {
                names.Add("sms");
            }
            if (SpecularNee)
            {
                names.Add("specular nee");
            }
            if (Nnee)
            {
                names.Add("nnee");
            }
            if (Snee)
            {
                names.Add("snee");
            }
            if (LineSampling != "none")
            {
                names.Add("line " + LineSampling);
            }
            if (IsMlt && ProgressiveNoise)
            {
                names.Add("noise aware");
            }
            return Integrator + (IsMlt ? " of " + PathEstimator : "") + (names.Count > 0 ? " · " + string.Join(", ", names) : "");
        }

        // The scene file that the render process is given: the text of the scene with this setup, written next to the scene so that the
        // files it names are found. The original is not touched.
        public static string WriteCopy(string sceneFile, string text)
        {
            string directory = Path.GetDirectoryName(Path.GetFullPath(sceneFile));
            string name = Path.GetFileNameWithoutExtension(sceneFile) + ".magiview2." + Guid.NewGuid().ToString("N").Substring(0, 8) + ".pbrt";
            string path = Path.Combine(directory, name);
            File.WriteAllText(path, text);
            return path;
        }

        // A string that identifies the setup, to tell whether two are the same
        public string Signature()
        {
            return string.Join("|", Integrator, PathEstimator, MutationsPerPixel, Number(LargeStepProbability), Number(Sigma), Chains, BootstrapSamples, ChainLength, Importance, Stages, NoiseVariant, ProgressiveNoise, ChainStartsAt,
                Sampler, MaxDepth, Footprint, Number(FootprintScale), ProxyTracing, Sms, SpecularNee, Nnee, Snee, LineSampling, Polarised, Regularize, Seed,
                CropWindow == null ? "full" : Number(CropWindow[0]) + "," + Number(CropWindow[1]) + "," + Number(CropWindow[2]) + "," + Number(CropWindow[3]));
        }

        // Private Methods
        private static string Quote(string value)
        {
            return "\"" + value + "\"";
        }

        private static string SetKind(string text, string directive, string kind)
        {
            SceneStatement statement = SceneText.FirstOf(SceneText.Parse(text), directive);
            if (statement == null || statement.Kind == kind)
            {
                return text;
            }
            int open = text.IndexOf('"', statement.Start);
            int close = open < 0 ? -1 : text.IndexOf('"', open + 1);
            if (open < 0 || close < open)
            {
                return text;
            }
            return text.Substring(0, open + 1) + kind + text.Substring(close);
        }

        private static string Put(string text, string directive, string type, string name, string value, bool present)
        {
            List<SceneStatement> statements = SceneText.Parse(text);
            SceneStatement statement = SceneText.FirstOf(statements, directive);
            if (statement == null)
            {
                return text;
            }
            if (present)
            {
                return SceneText.SetParameter(text, statement, type, name, value);
            }
            return SceneText.RemoveParameter(text, statement, name);
        }

        private static string Bool(bool value)
        {
            return value ? "true" : "false";
        }

        private static string Number(double value)
        {
            return value.ToString("0.######", CultureInfo.InvariantCulture);
        }

        private static bool ReadBool(SceneStatement statement, string name, bool fallback)
        {
            SceneParameter parameter = statement.Find(name);
            if (parameter == null)
            {
                return fallback;
            }
            string plain = parameter.Plain;
            return plain == "true" ? true : (plain == "false" ? false : fallback);
        }

        private static int ReadInt(SceneStatement statement, string name, int fallback)
        {
            SceneParameter parameter = statement.Find(name);
            int value;
            if (parameter != null && int.TryParse(parameter.Plain, NumberStyles.Integer, CultureInfo.InvariantCulture, out value))
            {
                return value;
            }
            return fallback;
        }

        private static double ReadDouble(SceneStatement statement, string name, double fallback)
        {
            SceneParameter parameter = statement.Find(name);
            double value;
            if (parameter != null && double.TryParse(parameter.Plain, NumberStyles.Float, CultureInfo.InvariantCulture, out value))
            {
                return value;
            }
            return fallback;
        }
    }
}
