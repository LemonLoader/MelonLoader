using System;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using MelonLoader.Il2CppAssemblyGenerator.Packages;
using MelonLoader.Il2CppAssemblyGenerator.Packages.Models;
using MelonLoader.Modules;
using MelonLoader.Utils;

namespace MelonLoader.Il2CppAssemblyGenerator
{
    internal class Core : MelonModule
    {
        internal static string BasePath = null;
        internal static string GameAssemblyPath = null;
        internal static string ManagedPath = null;

        internal static HttpClient webClient = null;

        internal static ExecutablePackage cpp2il = null;
        internal static Cpp2IL_StrippedCodeRegSupport cpp2il_scrs = null;

        internal static Packages.Il2CppInterop il2cppinterop = null;
        internal static UnityDependencies unitydependencies = null;
        internal static DeobfuscationMap deobfuscationMap = null;
        internal static DeobfuscationRegex deobfuscationRegex = null;

        internal static bool AssemblyGenerationNeeded = false;

        internal static MelonLogger.Instance Logger;

        public override void OnInitialize()
        {
            Logger = LoggerInstance;

            webClient = new();
            webClient.DefaultRequestHeaders.Add("User-Agent", $"{Properties.BuildInfo.Name} v{Properties.BuildInfo.Version}");

            AssemblyGenerationNeeded = LoaderConfig.Current.UnityEngine.ForceRegeneration;
            
            GameAssemblyPath = MelonEnvironment.Il2CppGameAssemblyPath;
            ManagedPath = MelonEnvironment.MelonManagedDirectory;
            BasePath = MelonEnvironment.Il2CppAssemblyGeneratorDirectory;
        }

        private static int Run()
        {
            Config.Initialize();

            if (!LoaderConfig.Current.UnityEngine.ForceOfflineGeneration)
                RemoteAPI.Contact();

#if ANDROID
            cpp2il = new Cpp2IL_Android();
#else
            Cpp2IL cpp2IL_netcore = new Cpp2IL();
            if (MelonUtils.IsWindows
                && (cpp2IL_netcore.VersionSem < Cpp2IL.NetCoreMinVersion))
                cpp2il = new Cpp2IL_NetFramework();
            else
                cpp2il = cpp2IL_netcore;
            cpp2il_scrs = new Cpp2IL_StrippedCodeRegSupport(cpp2il);
#endif

            il2cppinterop = new Packages.Il2CppInterop();
            unitydependencies = new UnityDependencies();
            deobfuscationMap = new DeobfuscationMap();
            deobfuscationRegex = new DeobfuscationRegex();

            Logger.Msg($"Using GameAssembly: {(string.IsNullOrEmpty(GameAssemblyPath) ? "null" : GameAssemblyPath)}");
            Logger.Msg($"Using Cpp2IL Version: {(string.IsNullOrEmpty(cpp2il.Version) ? "null" : cpp2il.Version)}");
            Logger.Msg($"Using Il2CppInterop Version = {(string.IsNullOrEmpty(il2cppinterop.Version) ? "null" : il2cppinterop.Version)}");
            Logger.Msg($"Using Unity Dependencies Version = {(string.IsNullOrEmpty(unitydependencies.Version) ? "null" : unitydependencies.Version)}");
            Logger.Msg($"Using Deobfuscation Regex = {(string.IsNullOrEmpty(deobfuscationRegex.Regex) ? "null" : deobfuscationRegex.Regex)}");

            if (!cpp2il.Setup()
#if !ANDROID
                || !cpp2il_scrs.Setup()
#endif
                || !il2cppinterop.Setup()
                || !unitydependencies.Setup()
                || !deobfuscationMap.Setup())
                return 1;

            deobfuscationRegex.Setup();

            string CurrentGameAssemblyHash;
            Logger.Msg("Checking GameAssembly...");
            MelonDebug.Msg($"Last GameAssembly Hash: {Config.Values.GameAssemblyHash}");
            MelonDebug.Msg($"Current GameAssembly Hash: {CurrentGameAssemblyHash = MelonUtils.ComputeSimpleSHA512Hash(GameAssemblyPath)}");

            if (string.IsNullOrEmpty(Config.Values.GameAssemblyHash)
                || !Config.Values.GameAssemblyHash.Equals(CurrentGameAssemblyHash))
                AssemblyGenerationNeeded = true;

            if (!AssemblyGenerationNeeded)
            {
                Logger.Msg("Assembly is up to date. No Generation Needed.");
                return 0;
            }
            Logger.Msg("Assembly Generation Needed!");

            cpp2il.Cleanup();
            il2cppinterop.Cleanup();

#if ANDROID
            if (!TryUsePregenerated(CurrentGameAssemblyHash))
#endif
            {
                if (!cpp2il.Execute())
                {
                    if (!LoaderConfig.Current.UnityEngine.KeepCpp2ILOutput)
                        cpp2il.Cleanup();
                    return 1;
                }

                if (!il2cppinterop.Execute())
                {
                    if (!LoaderConfig.Current.UnityEngine.KeepCpp2ILOutput)
                        cpp2il.Cleanup();
                    il2cppinterop.Cleanup();
                    return 1;
                }
            }

            OldFiles_Cleanup();
            OldFiles_LAM();

            if (!LoaderConfig.Current.UnityEngine.KeepCpp2ILOutput)
                cpp2il.Cleanup();
            il2cppinterop.Cleanup();

            Logger.Msg("Assembly Generation Successful!");
            deobfuscationRegex.Save();
            Config.Values.GameAssemblyHash = CurrentGameAssemblyHash;
            Config.Save();

            return 0;
        }

#if ANDROID
        // Bump when assemblies generated by older Il2CppInterop builds shouldn't be used anymore
        private const int PregeneratedRevision = 1;

        private static bool TryUsePregenerated(string hash)
        {
            // Pregenerated assemblies would ignore these settings
            var config = LoaderConfig.Current.UnityEngine;
            if (config.ForceOfflineGeneration || config.ForceRegeneration || !string.IsNullOrEmpty(config.ForceGeneratorRegex))
                return false;

            string url = $"https://github.com/LemonLoader/PregeneratedInteropData/raw/refs/heads/main/{hash}_r{PregeneratedRevision}.zip";
            string zipPath = Path.Combine(BasePath, "Pregenerated.zip");

            Logger.Msg("Checking for Pregenerated Assemblies...");
            try
            {
                webClient.DownloadFile(url, zipPath);

                Directory.CreateDirectory(il2cppinterop.OutputFolder);
                int count = 0;
                using (ZipArchive zip = ZipFile.OpenRead(zipPath))
                {
                    foreach (ZipArchiveEntry entry in zip.Entries)
                    {
                        if (!entry.FullName.StartsWith("MelonLoader/Il2CppAssemblies/") || !entry.Name.EndsWith(".dll"))
                            continue;
                        entry.ExtractToFile(Path.Combine(il2cppinterop.OutputFolder, entry.Name), true);
                        count++;
                    }
                }

                if (count == 0)
                    throw new InvalidDataException("The archive has no assemblies");

                Logger.Msg($"Using {count} Pregenerated Assemblies");
                return true;
            }
            catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.NotFound)
            {
                Logger.Msg("No Pregenerated Assemblies for this game version");
            }
            catch (Exception ex)
            {
                Logger.Warning($"Failed to use Pregenerated Assemblies, generating instead: {ex}");
            }
            finally
            {
                File.Delete(zipPath);
            }

            il2cppinterop.Cleanup();
            return false;
        }
#endif

        private static void OldFiles_Cleanup()
        {
            if (Config.Values.OldFiles.Count <= 0)
                return;
            for (int i = 0; i < Config.Values.OldFiles.Count; i++)
            {
                string filename = Config.Values.OldFiles[i];
                string filepath = Path.Combine(MelonEnvironment.Il2CppAssembliesDirectory, filename);
                if (File.Exists(filepath))
                {
                    Logger.Msg("Deleting " + filename);
                    File.Delete(filepath);
                }
            }
            Config.Values.OldFiles.Clear();
        }

        private static void OldFiles_LAM()
        {
            string[] filepathtbl = Directory.GetFiles(il2cppinterop.OutputFolder);
            string il2CppAssembliesDirectory = MelonEnvironment.Il2CppAssembliesDirectory;
            for (int i = 0; i < filepathtbl.Length; i++)
            {
                string filepath = filepathtbl[i];
                string filename = Path.GetFileName(filepath);
                Logger.Msg("Moving " + filename);
                Config.Values.OldFiles.Add(filename);
                string newfilepath = Path.Combine(il2CppAssembliesDirectory, filename);
                if (File.Exists(newfilepath))
                    File.Delete(newfilepath);
                Directory.CreateDirectory(il2CppAssembliesDirectory);
                File.Move(filepath, newfilepath);
            }
            Config.Save();
        }
    }
}