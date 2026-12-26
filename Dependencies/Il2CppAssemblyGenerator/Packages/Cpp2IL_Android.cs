#if ANDROID
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using Cpp2IL.Core;
using Cpp2IL.Core.Api;
using Cpp2IL.Core.Logging;
using MelonLoader.InternalUtils;
using MelonLoader.Utils;

namespace MelonLoader.Il2CppAssemblyGenerator.Packages
{
    // Android can't run a downloaded executable, so Cpp2IL is shipped as a library and runs in-process
    internal class Cpp2IL_Android : Models.ExecutablePackage
    {
        internal Cpp2IL_Android()
        {
            Version = typeof(Cpp2IlApi).Assembly
                .GetCustomAttribute<AssemblyInformationalVersionAttribute>()
                ?.InformationalVersion;

            Name = nameof(Cpp2IL);
            Destination = Path.Combine(Core.BasePath, Name);
            OutputFolder = Path.Combine(Destination, "cpp2il_out");
        }

        internal override bool ShouldSetup()
            => string.IsNullOrEmpty(Config.Values.DumperVersion)
            || !Config.Values.DumperVersion.Equals(Version);

        // Nothing to download, only regenerate when the bundled version changed
        internal override bool Setup()
        {
            if (!ShouldSetup())
                return true;

            Core.AssemblyGenerationNeeded = true;
            Save();
            return true;
        }

        internal override void Save()
            => Save(ref Config.Values.DumperVersion);

        internal override bool Execute()
        {
            Core.Logger.Msg($"Executing {Name}...");
            try
            {
                Run();
                return true;
            }
            catch (Exception ex)
            {
                Core.Logger.Error($"Failed to Execute {Name}!", ex);
                return false;
            }
        }

        // Based on Cpp2IL's Program.MainWithArgs
        private void Run()
        {
            Logger.InfoLog += LogInfo;
            Logger.WarningLog += LogWarning;
            Logger.ErrorLog += LogError;
            Logger.VerboseLog += LogVerbose;

            try
            {
                Cpp2IlApi.Init(Path.Combine(Destination, "Plugins"));

                var format = OutputFormatRegistry.GetFormat("dummydll");
                format.OnOutputFormatSelected();

                Cpp2IlApi.InitializeLibCpp2Il(
                    File.ReadAllBytes(Core.GameAssemblyPath),
                    APKAssetManager.GetAssetBytes("bin/Data/Managed/Metadata/global-metadata.dat"),
                    UnityInformationHandler.EngineVersion);
                var context = Cpp2IlApi.CurrentAppContext;

                var layers = new[]
                {
                    "attributeanalyzer",
                    "attributeinjector",
                    LoaderConfig.Current.UnityEngine.EnableCpp2ILCallAnalyzer ? "callanalyzer" : null,
                    LoaderConfig.Current.UnityEngine.EnableCpp2ILNativeMethodDetector ? "nativemethoddetector" : null,
                }.Where(id => id != null).Select(ProcessingLayerRegistry.GetById).ToList();

                foreach (var layer in layers.ToArray())
                    layer.PreProcess(context, layers);

                foreach (var layer in layers)
                {
                    Core.Logger.Msg($"Running {layer.Name}...");
                    layer.Process(context);
                }

                Core.Logger.Msg($"Outputting as {format.OutputFormatName}...");
                format.DoOutput(context, OutputFolder);

                Cpp2IlPluginManager.CallOnFinish();
            }
            finally
            {
                // The model is large and interop generation runs next in this same process
                Cpp2IlApi.ResetInternalState();
                GC.Collect();

                Logger.InfoLog -= LogInfo;
                Logger.WarningLog -= LogWarning;
                Logger.ErrorLog -= LogError;
                Logger.VerboseLog -= LogVerbose;
            }
        }

        private static void LogInfo(string message, string source) => Core.Logger.Msg($"[{source}] {message.TrimEnd()}");
        private static void LogWarning(string message, string source) => Core.Logger.Warning($"[{source}] {message.TrimEnd()}");
        private static void LogError(string message, string source) => Core.Logger.Error($"[{source}] {message.TrimEnd()}");
        private static void LogVerbose(string message, string source) => MelonDebug.Msg($"[{source}] {message.TrimEnd()}");
    }
}
#endif
