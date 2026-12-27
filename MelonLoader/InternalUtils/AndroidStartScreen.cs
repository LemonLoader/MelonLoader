#if ANDROID
using System;
using MelonLoader.Logging;
using MelonLoader.Utils;

namespace MelonLoader.InternalUtils
{
    /// <summary>Shows assembly generation on the loading screen, following the generator's log.</summary>
    internal static class AndroidStartScreen
    {
        // Percentages are from how long each step took on a Pixel 9 Pro
        private static readonly Step[] Steps =
        [
            new("Downloading UnityDependencies", 0, "Downloading Unity dependencies"),
            new("Assembly Generation Needed!", 0, "Preparing to generate assemblies"),
            new("Checking for Pregenerated Assemblies", 0, "Checking for pregenerated assemblies"),
            new("Executing Cpp2IL", 1, "Reading the game's code"),
            new("[Program] Creating application model", 4, "Reading the game's code"),
            new("Running Attribute Injector", 8, "Reading the game's code"),
            new("Outputting as", 13, "Dumping the game's assemblies"),
            new("Reading dumped assemblies", 41, "Generating assemblies"),
            new("Creating members", 44, "Generating assemblies"),
            new("Finalizing method declarations", 49, "Generating assemblies"),
            new("Filling method parameters", 56, "Generating assemblies"),
            new("Creating field accessors", 61, "Generating assemblies"),
            new("Filling methods", 65, "Generating assemblies"),
            new("Creating properties", 68, "Generating assemblies"),
            new("Unstripping methods", 70, "Generating assemblies"),
            new("Unstripping method bodies", 72, "Generating assemblies"),
            new("Writing assemblies", 79, "Saving assemblies"),
            new("Cleaning up", 90, "Saving assemblies"),
            new("Moving ", 91, "Saving assemblies"),
            new("Assembly Generation Successful!", 100, "Loading mods"),
        ];

        private class Step(string message, int percent, string status)
        {
            public readonly string Message = message;
            public readonly int Percent = percent;
            public readonly string Status = status;
        }

        private static int lastStep = -1;

        internal static int Run(LemonFunc<int> function)
        {
            MelonLogger.MsgDrawingCallbackHandler += OnLog;
            try
            {
                return function();
            }
            finally
            {
                MelonLogger.MsgDrawingCallbackHandler -= OnLog;
            }
        }

        private static void OnLog(ColorARGB sectionColor, ColorARGB textColor, string section, string text)
        {
            if (section != "Il2CppAssemblyGenerator" || text == null)
                return;

            int step = Array.FindIndex(Steps, s => text.StartsWith(s.Message, StringComparison.Ordinal));
            if (step <= lastStep)
                return;

            // Nothing is shown when the assemblies are up to date
            if (lastStep == -1)
                AndroidLoadingScreen.Show(true);

            lastStep = step;
            AndroidLoadingScreen.Update(Steps[step].Status, Steps[step].Percent);
        }
    }
}
#endif
