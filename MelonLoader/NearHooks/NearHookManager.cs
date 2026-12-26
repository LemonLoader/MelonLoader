#if ANDROID && NET6_0_OR_GREATER
#nullable enable
using System;
using System.Collections.Generic;
using MelonLoader.InternalUtils;
using MelonLoader.Utils;

namespace MelonLoader.NearHooks;

/// <summary>The provider shared by Il2CppInterop and native hooks, so they allocate slots from the same pool.</summary>
internal static class NearHookManager
{
    private static readonly Lazy<NearHookDetourProvider> s_Provider = new(CreateProvider);
    private static readonly Dictionary<nint, IDisposable> s_Hooks = new();

    public static NearHookDetourProvider Provider => s_Provider.Value;

    /// <summary>Hooks <paramref name="target"/> and returns the entry point that calls the original.</summary>
    public static nint Attach(nint target, nint detour)
    {
        lock (s_Hooks)
        {
            if (s_Hooks.ContainsKey(target))
                throw new InvalidOperationException($"0x{target:X} is already hooked");

            var hook = Provider.Create(target, detour, NativeFunctionInfo.GetSize(target), out var trampoline);
            s_Hooks.Add(target, hook);
            return trampoline;
        }
    }

    public static void Detach(nint target)
    {
        lock (s_Hooks)
        {
            if (s_Hooks.Remove(target, out var hook))
                hook.Dispose();
        }
    }

    private static NearHookDetourProvider CreateProvider()
    {
        var dobby = DobbyBackend.FromBootstrap(BootstrapInterop.Handle);

        TrampolinePool? pool = null;
        try
        {
            var il2cpp = System.Runtime.InteropServices.NativeLibrary.Load(MelonEnvironment.Il2CppGameAssemblyPath);
            pool = TrampolinePool.ForImageContaining(System.Runtime.InteropServices.NativeLibrary.GetExport(il2cpp, "il2cpp_init"));
        }
        catch (Exception ex)
        {
            MelonLogger.Warning($"Couldn't set up the trampoline pool, small functions can't be hooked: {ex.Message}");
        }

        return new NearHookDetourProvider(dobby, pool);
    }
}
#endif
