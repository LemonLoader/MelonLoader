#if ANDROID
using MelonLoader.Bootstrap.Proxy.Android;
using MelonLoader.Java;
using MelonLoader.Utils;

namespace MelonLoader.Bootstrap.Logging;

/// <summary>Saves the game's logcat, including native crash dumps, and reports why it last closed.</summary>
internal static class AndroidPlayerLogs
{
    private const long MaxLogSize = 16 * 1024 * 1024;

    private static readonly string LogPath = Path.Combine(LoaderConfig.Current.Loader.BaseDirectory, "MelonLoader", "Logcat.log");
    private static readonly string OldLogsDirectory = Path.Combine(LoaderConfig.Current.Loader.BaseDirectory, "MelonLoader", "Logs", "Logcat");

    internal static void Start()
    {
        string? previousLog = null;
        Try("keep the previous logcat", () => previousLog = KeepPreviousLog());
        Try("check why the game last closed", () => ReportLastExit(previousLog));
        Try("remove old logcat files", RemoveOldLogs);
        Try("capture logcat", StartLogcat);
    }

    private static void Try(string what, Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            JNI.ExceptionClear();
            Core.Logger.Warning($"Failed to {what}: {ex.Message}");
        }
    }

    private static string? KeepPreviousLog()
    {
        if (!File.Exists(LogPath))
            return null;

        Directory.CreateDirectory(OldLogsDirectory);
        string path = Path.Combine(OldLogsDirectory, $"{File.GetLastWriteTime(LogPath):yyyy-MM-dd_HH-mm-ss}.log");
        File.Move(LogPath, path, true);
        return path;
    }

    private static void RemoveOldLogs()
    {
        uint maxLogs = LoaderConfig.Current.Logs.MaxLogs;
        if (maxLogs == 0 || !Directory.Exists(OldLogsDirectory))
            return;

        foreach (FileInfo file in new DirectoryInfo(OldLogsDirectory).GetFiles().OrderByDescending(f => f.Name).Skip((int)maxLogs))
            file.Delete();
    }

    private static void StartLogcat()
    {
        // Not limited to this process: crash dumps come from a separate one. Apps only ever see their own logs.
        // Redirected by a shell because logcat's -f option buffers, which loses the end of a crash.
        long since = DateTimeOffset.UtcNow.ToUnixTimeSeconds() - 5;
        string[] command = ["/system/bin/sh", "-c", $"exec logcat -b main,system,crash -v threadtime -T {since}.0 MelonLoader:S '*:V' >> '{LogPath}' 2>&1"];

        using JObjectArray<JString> args = JNI.NewObjectArray<JString>(command.Length, JNI.FindClass("java/lang/String"));
        for (int i = 0; i < command.Length; i++)
        {
            using JString arg = JNI.NewString(command[i]);
            args[i] = arg;
        }

        JClass runtimeClass = JNI.FindClass("java/lang/Runtime");
        using JObject runtime = runtimeClass.CallStaticObjectMethod<JObject>("getRuntime", "()Ljava/lang/Runtime;");
        using JObject process = runtimeClass.CallObjectMethod<JObject>(runtime, "exec", "([Ljava/lang/String;)Ljava/lang/Process;", new JValue(args));
        ThrowIfFailed(process, "couldn't run logcat");

        new Thread(LimitLogSize) { IsBackground = true, Name = "Logcat size" }.Start();
    }

    private static void LimitLogSize()
    {
        while (true)
        {
            Thread.Sleep(TimeSpan.FromSeconds(30));
            try
            {
                using FileStream file = new(LogPath, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite | FileShare.Delete);
                if (file.Length <= MaxLogSize)
                    continue;

                // logcat appends, so it carries on after the part that's kept
                byte[] newest = new byte[MaxLogSize / 2];
                file.Seek(-newest.Length, SeekOrigin.End);
                file.ReadExactly(newest);
                file.SetLength(0);
                file.Write(newest);
            }
            catch (Exception ex)
            {
                MelonDebug.Log($"Failed to limit the logcat size: {ex.Message}");
            }
        }
    }

    private static void ReportLastExit(string? previousLog)
    {
        // ApplicationExitInfo was added in Android 11
        if (AndroidBootstrap.ApiLevel < 30)
            return;

        JClass activityThread = JNI.FindClass("android/app/ActivityThread");
        using JObject application = activityThread.CallStaticObjectMethod<JObject>("currentApplication", "()Landroid/app/Application;");
        using JString service = JNI.NewString("activity");
        using JObject manager = JNI.FindClass("android/content/Context")
            .CallObjectMethod<JObject>(application, "getSystemService", "(Ljava/lang/String;)Ljava/lang/Object;", new JValue(service));
        ThrowIfFailed(manager, "no ActivityManager");

        using JString package = JNI.NewString(AndroidBootstrap.PackageName!);
        using JObject exits = JNI.FindClass("android/app/ActivityManager")
            .CallObjectMethod<JObject>(manager, "getHistoricalProcessExitReasons", "(Ljava/lang/String;II)Ljava/util/List;", new JValue(package), new JValue(0), new JValue(0));
        ThrowIfFailed(exits, "no exit history");

        JClass listClass = JNI.FindClass("java/util/List");
        JClass exitClass = JNI.FindClass("android/app/ApplicationExitInfo");
        int count = listClass.CallMethod<int>(exits, "size", "()I");

        // Newest first; skips helper processes such as WebView's
        for (int i = 0; i < count; i++)
        {
            using JObject exit = listClass.CallObjectMethod<JObject>(exits, "get", "(I)Ljava/lang/Object;", new JValue(i));
            using JString processName = exitClass.CallObjectMethod<JString>(exit, "getProcessName", "()Ljava/lang/String;");
            if (processName.GetString() != AndroidBootstrap.PackageName)
                continue;

            ReportExit(exitClass, exit, previousLog);
            return;
        }
    }

    private static void ReportExit(JClass exitClass, JObject exit, string? previousLog)
    {
        int reason = exitClass.CallMethod<int>(exit, "getReason", "()I");
        string? cause = reason switch
        {
            2 => $"killed by signal {exitClass.CallMethod<int>(exit, "getStatus", "()I")}",
            3 => "Android ran out of memory",
            4 => "Java crash",
            5 => "native crash",
            6 => "it stopped responding (ANR)",
            7 => "it failed to start",
            9 => "it used too many resources",
            _ => null, // closed normally, by the user or by an update
        };
        if (cause == null)
            return;

        DateTime time = DateTimeOffset.FromUnixTimeMilliseconds(exitClass.CallMethod<long>(exit, "getTimestamp", "()J")).LocalDateTime;
        using JString description = exitClass.CallObjectMethod<JString>(exit, "getDescription", "()Ljava/lang/String;");
        string details = description.Valid() ? $" ({description.GetString()})" : "";
        Core.Logger.Warning($"The game last closed at {time:yyyy-MM-dd HH:mm:ss}: {cause}{details}");

        if (previousLog != null)
            Core.Logger.Warning($"Its logcat is in {previousLog}");

        // Only ANR traces are text
        if (reason != 6)
            return;

        using JObject trace = exitClass.CallObjectMethod<JObject>(exit, "getTraceInputStream", "()Ljava/io/InputStream;");
        JNI.ExceptionClear();
        if (!trace.Valid())
            return;

        Directory.CreateDirectory(OldLogsDirectory);
        string tracePath = Path.Combine(OldLogsDirectory, $"{time:yyyy-MM-dd_HH-mm-ss}_ANR.txt");
        using APKAssetManager.APKAssetStream input = new(trace);
        using FileStream output = File.Create(tracePath);
        input.CopyTo(output);
        Core.Logger.Warning($"Its thread stacks are in {tracePath}");
    }

    private static void ThrowIfFailed(JObject result, string message)
    {
        JNI.CheckExceptionAndThrow();
        if (!result.Valid())
            throw new InvalidOperationException(message);
    }
}
#endif
