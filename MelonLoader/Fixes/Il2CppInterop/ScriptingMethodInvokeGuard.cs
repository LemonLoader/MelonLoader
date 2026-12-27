#if ANDROID && NET6_0_OR_GREATER
using System;
using MelonLoader.NearHooks;
using Microsoft.Extensions.Logging;
using Guard = Il2CppInterop.Runtime.Injection.ScriptingMethodInvokeGuard;

namespace MelonLoader.Fixes.Il2CppInterop
{
    // Unity can call methods the game stripped before Il2CppInterop starts, so guard against them early
    internal static class ScriptingMethodInvokeGuard
    {
        internal static void Install()
        {
            try { Guard.Install(NearHookManager.Provider, new GuardLogger()); }
            catch (Exception ex) { MelonLogger.Warning($"Failed to guard against stripped methods: {ex}"); }
        }

        private class GuardLogger : ILogger
        {
            public IDisposable BeginScope<TState>(TState state) => null;
            public bool IsEnabled(LogLevel level) => level >= LogLevel.Warning || MelonDebug.IsEnabled();

            public void Log<TState>(LogLevel level, EventId id, TState state, Exception exception, Func<TState, Exception, string> formatter)
            {
                string message = formatter(state, exception);
                if (exception != null)
                    message += $"\n{exception}";

                if (level >= LogLevel.Warning)
                    MelonLogger.Warning(message);
                else
                    MelonDebug.Msg(message);
            }
        }
    }
}
#endif
