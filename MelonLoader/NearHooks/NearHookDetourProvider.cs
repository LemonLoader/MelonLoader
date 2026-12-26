#if ANDROID && NET6_0_OR_GREATER
#nullable enable
using System;
using System.Runtime.InteropServices;
using Il2CppInterop.Runtime.Injection;
using MelonLoader.CoreClrUtils;

namespace MelonLoader.NearHooks;

/// <summary>
/// Dobby-based detour provider that can hook functions down to a single instruction. Functions shorter than a full
/// absolute jump are patched with one "b" to a trampoline slot within branch range, and the slot jumps to the
/// replacement. Based on <see href="https://github.com/All-Of-Us-Mods/FusionCore/blob/among-us/unityLibrary/src/main/jni/fusion/src/hooking/safehook.cpp">FusionCore's safehook by XtraCube</see>.
/// </summary>
internal sealed class NearHookDetourProvider(DobbyBackend dobby, TrampolinePool? pool) : IDetourProvider
{
    // Dobby's near-branch mode is a global toggle
    private static readonly object s_DobbyLock = new();

    public int MinimumPatchSize => pool != null ? 4 : Arm64.AbsoluteJumpSize;

    public IDisposable Create(nint original, nint target, int functionSize, out nint trampoline)
    {
        if (functionSize == 0 || functionSize >= Arm64.AbsoluteJumpSize)
        {
            lock (s_DobbyLock)
                trampoline = dobby.Hook(original, target);
            return new Hook(dobby, original, null, 0);
        }

        if (functionSize < MinimumPatchSize || pool == null)
            throw new InvalidOperationException($"The function at 0x{original:X} is {functionSize} bytes, too small to hook");

        if (!pool.TryAllocate((ulong)original, out var slot))
            throw new InvalidOperationException($"No trampoline slot within branch range of 0x{original:X}");

        try
        {
            Span<byte> jump = stackalloc byte[Arm64.AbsoluteJumpSize];
            Arm64.WriteAbsoluteJump(jump, (ulong)target);
            dobby.CodePatch((nint)slot, jump);

            lock (s_DobbyLock)
            {
                dobby.SetNearBranch(true);
                try
                {
                    trampoline = dobby.Hook(original, (nint)slot);
                }
                finally
                {
                    dobby.SetNearBranch(false);
                }
            }
        }
        catch
        {
            pool.Release(slot);
            throw;
        }

        return new Hook(dobby, original, pool, slot);
    }

    public IDetour Create<TDelegate>(nint original, TDelegate target) where TDelegate : Delegate =>
        new Detour(this, original, target, NativeFunctionInfo.GetSize(original));

    private sealed class Detour : IDetour
    {
        private readonly NearHookDetourProvider _provider;
        private readonly int _functionSize;
        private Delegate? _target;
        private IDisposable? _hook;

        public nint Target { get; }
        nint IDetour.Detour => _detour;
        public nint OriginalTrampoline => _trampoline;

        private nint _detour;
        private nint _trampoline;

        public Detour(NearHookDetourProvider provider, nint original, Delegate target, int functionSize)
        {
            _provider = provider;
            Target = original;
            _target = target;
            _functionSize = functionSize;

            // Il2CppInterop asks for the trampoline before it calls Apply
            Apply();
        }

        public void Apply()
        {
            if (_hook != null || _target == null)
                return;

            _detour = CoreClrDelegateFixer.GetFixedPointerForDelegate(_target);
            _hook = _provider.Create(Target, _detour, _functionSize, out _trampoline);
            NativeStackWalk.RegisterHookAddr((ulong)Target, $"Il2CppInterop detour of 0x{Target:X} -> 0x{_detour:X}");
        }

        public T GenerateTrampoline<T>() where T : Delegate =>
            _trampoline == 0 ? null! : Marshal.GetDelegateForFunctionPointer<T>(_trampoline);

        public void Dispose()
        {
            if (_hook == null)
                return;

            _hook.Dispose();
            _hook = null;
            NativeStackWalk.UnregisterHookAddr((ulong)Target);
            CoreClrDelegateFixer.Unpin(_target!.Method);
            _target = null;
            _detour = 0;
            _trampoline = 0;
        }
    }

    private sealed class Hook(DobbyBackend dobby, nint original, TrampolinePool? pool, ulong slot) : IDisposable
    {
        private bool _disposed;

        public void Dispose()
        {
            if (_disposed)
                return;
            _disposed = true;

            lock (s_DobbyLock)
                dobby.Destroy(original);
            if (pool != null && slot != 0)
                pool.Release(slot);
        }
    }
}
#endif
