using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace MelonLoader.Bootstrap.Utils;

public static unsafe partial class Dobby
{
    [LibraryImport("*", EntryPoint = "DobbyHook")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    private static partial int Hook(nint target, nint detour, ref nint original);

    [LibraryImport("*", EntryPoint = "DobbyDestroy")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    private static partial int Destroy(nint target);

#if ANDROID
    private const int ProtRead = 1;
    private const int ProtWrite = 2;
    private const int ProtExec = 4;

    [LibraryImport("*", EntryPoint = "mprotect")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    private static partial int MProtect(nint address, nuint length, int protection);

    [LibraryImport("*", EntryPoint = "ClearCache")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    private static partial void ClearCache(nint start, nint end);

    // The x86 Dobby builds lack the near-branch toggles
    [LibraryImport("*", EntryPoint = "dobby_enable_near_branch_trampoline")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial void EnableNearBranch();

    [LibraryImport("*", EntryPoint = "dobby_disable_near_branch_trampoline")]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    public static partial void DisableNearBranch();
#endif

    public static nint HookAttach(nint target, nint detour)
    {
        nint original = 0;
        if (Hook(target, detour, ref original) != 0)
        {
            throw new AccessViolationException($"Could not prepare patch to target {target:X}");
        }
        return original;
    }

    public static void HookDetach(nint target)
    {
        var result = Destroy(target);
        if (result is not 0 and not -1)
        {
            throw new AccessViolationException($"Could not destroy patch for target {target:X}");
        }
    }

#if ANDROID
    // Dobby links to this instead of its own CodePatch, which crashes when a patch crosses into the next page
    [UnmanagedCallersOnly(EntryPoint = "CodePatch", CallConvs = [typeof(CallConvCdecl)])]
    private static int CodePatchExport(nint address, byte* buffer, uint size)
    {
        CodePatch(address, buffer, size);
        return 0;
    }

    public static void CodePatch(nint address, byte* buffer, uint size)
    {
        nint end = address + (nint)size;
        nint firstPage = address & -(nint)Environment.SystemPageSize;
        nuint length = (nuint)(end - firstPage);

        if (MProtect(firstPage, length, ProtRead | ProtWrite | ProtExec) != 0)
            Core.Logger.Error($"Could not make the code at {address:X} writable");

        Buffer.MemoryCopy(buffer, (void*)address, size, size);
        MProtect(firstPage, length, ProtRead | ProtExec);
        ClearCache(address, end);
    }
#endif
}