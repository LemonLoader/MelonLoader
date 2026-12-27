#if ANDROID
#nullable enable
using MelonLoader.Java;
using System;

namespace MelonLoader.Utils;

/// <summary>
/// Calls com.lemonloader.LoadingScreen, which the installer adds to the APK. Does nothing if it's missing.
/// The Bootstrap has its own copy of this class, but both control the same screen.
/// </summary>
internal static class AndroidLoadingScreen
{
    private static readonly JClass? Helper = FindHelper();
    private static readonly JMethodID UpdateMethod = Helper?.GetStaticMethodID("update", "(Ljava/lang/String;I)V") ?? default;

    internal static bool Available => Helper != null;

    // allowPanel: whether Unity can already lose focus, which showing it on Quest needs
    internal static void Show(bool allowPanel) => Try(() =>
    {
        JClass unityPlayer = JNI.FindClass("com/unity3d/player/UnityPlayer");
        using JObject activity = unityPlayer.GetStaticObjectField<JObject>("currentActivity", "Landroid/app/Activity;");
        Helper!.CallStaticVoidMethod("show", "(Landroid/app/Activity;Z)V", new JValue(activity), new JValue(allowPanel));
    });

    // The percentage is negative when unknown
    internal static void Update(string status, int percent) => Try(() =>
    {
        using JString text = JNI.NewString(status);
        JNI.CallStaticVoidMethod(Helper!, UpdateMethod, new JValue(text), new JValue(percent));
    });

    internal static void Hide() => Try(() => Helper!.CallStaticVoidMethod("hide", "()V"));

    /// <summary>System.load, but it also works on threads that weren't started by Java.</summary>
    internal static void LoadLibrary(string path)
    {
        using JString pathString = JNI.NewString(path);
        JClass loader = Helper ?? JNI.FindClass("java/lang/System");
        loader.CallStaticVoidMethod(Helper != null ? "loadLibrary" : "load", "(Ljava/lang/String;)V", new JValue(pathString));
        JNI.CheckExceptionAndThrow();
    }

    private static JClass? FindHelper()
    {
        JClass found = JNI.FindClass("com/lemonloader/LoadingScreen");
        return found.Valid() ? found : null;
    }

    // Loading has to continue even if the screen doesn't work
    private static void Try(Action action)
    {
        if (Helper == null)
            return;

        try
        {
            action();
        }
        catch
        {
            // the Java side logs its own errors
        }
        JNI.ExceptionClear();
    }
}
#endif
