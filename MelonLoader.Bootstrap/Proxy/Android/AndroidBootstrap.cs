#if ANDROID
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;
using System.Text;
using MelonLoader.Java;
using MelonLoader.Utils;

namespace MelonLoader.Bootstrap.Proxy.Android;

public static class AndroidBootstrap
{
    public static string? PackageName { get; private set; }
    public static string? DotnetDir { get; private set; }
    public static int ApiLevel { get; private set; } = 0;

    private const string CopyMarker = ".copy_complete";
    private static bool dataPrepared;

    /// <summary>Removes data from before the APK was last patched. Runs before logging starts, because the logs are in there too.</summary>
    public static void RemoveOldData(DateTimeOffset patchDate)
    {
        DotnetDir = $"/data/data/{PackageName}/dotnet";

        foreach (string folder in new[] { Path.Combine(Exports.DataDir, "MelonLoader"), DotnetDir })
        {
            string marker = Path.Combine(folder, CopyMarker);
            if (Directory.Exists(folder) && !(File.Exists(marker) && File.GetLastWriteTimeUtc(marker) > patchDate))
                Directory.Delete(folder, true);
        }
    }

    /// <summary>Copies the data that's missing out of the APK and loads the library .NET's crypto needs.</summary>
    public static void PrepareData()
    {
        if (dataPrepared)
            return;

        CopyAssetFolder("MelonLoader", Exports.DataDir);
        CopyAssetFolder("dotnet", $"/data/data/{PackageName}");

        // Loaded through Java, which registers it for native-method lookup (the trust manager calls back into it) and runs its JNI_OnLoad
        AndroidLoadingScreen.LoadLibrary(Path.Combine(DotnetDir!, "native", "libSystem.Security.Cryptography.Native.Android.so"));
        dataPrepared = true;
    }

    private static void CopyAssetFolder(string assetName, string targetBase)
    {
        string marker = Path.Combine(targetBase, assetName, CopyMarker);
        if (File.Exists(marker))
        {
            Exports.AndroidLog($"{assetName} folder is already up-to-date");
            return;
        }

        Exports.AndroidLog($"Copying {assetName} assets...");
        AndroidLoadingScreen.Show(false);
        AndroidLoadingScreen.Update("Copying files", -1);

        APKAssetManager.SaveItemToDirectory(assetName, targetBase, includeInitial: true);
        File.WriteAllText(marker, $"Copied at {DateTime.UtcNow:o}");
        Exports.AndroidLog($"Copied {assetName} assets");
    }
    
    public static string GetDataDir()
    {
        JClass unityPlayer = JNI.FindClass("com/unity3d/player/UnityPlayer");
        JFieldID activityFieldId = JNI.GetStaticFieldID(unityPlayer, "currentActivity", "Landroid/app/Activity;");
        using JObject currentActivityObj = JNI.GetStaticObjectField<JObject>(unityPlayer, activityFieldId);
        using JString callObjectMethod = JNI.CallObjectMethod<JString>(currentActivityObj, JNI.GetMethodID(JNI.GetObjectClass(currentActivityObj), "getPackageName", "()Ljava/lang/String;"));
        PackageName = callObjectMethod.GetString();
    
        JClass environment = JNI.FindClass("android/os/Environment");
        using JObject getExtDir = JNI.CallStaticObjectMethod<JObject>(environment, JNI.GetStaticMethodID(environment, "getExternalStorageDirectory", "()Ljava/io/File;"));
    
        JMethodID jMethodId = JNI.GetMethodID(JNI.GetObjectClass(getExtDir), "toString", "()Ljava/lang/String;");
        using JString objectMethod = JNI.CallObjectMethod<JString>(getExtDir, jMethodId);
        
        return Path.Combine(objectMethod.GetString(), "MelonLoader", PackageName);
    }
    
    // TODO: test multiple android versions
    public static bool EnsurePerms()
    {
        JClass versionClass = JNI.FindClass("android/os/Build$VERSION");
        JFieldID sdkIntField = JNI.GetStaticFieldID(versionClass, "SDK_INT", "I");
        ApiLevel = JNI.GetStaticField<int>(versionClass, sdkIntField);
        Exports.AndroidLog($"Android API Level: {ApiLevel}");

        JClass threadClass = JNI.FindClass("android/app/ActivityThread");
        JMethodID currentActivityThreadId = JNI.GetStaticMethodID(threadClass, "currentActivityThread", "()Landroid/app/ActivityThread;");
        using JObject currentActivityThread = JNI.CallStaticObjectMethod<JObject>(threadClass, currentActivityThreadId);

        JMethodID getApplicationMethodId = JNI.GetMethodID(JNI.GetObjectClass(currentActivityThread), "getApplication", "()Landroid/app/Application;");
        using JObject currentActivityObj = JNI.CallObjectMethod<JObject>(currentActivityThread, getApplicationMethodId);

        if (!CheckManageAllFilesPermission(currentActivityObj))
        {
            Exports.AndroidLog("Failed to get MANAGE_ALL_FILES permission.");
            return false;
        }

        if (!EnsureStoragePermission())
        {
            Exports.AndroidLog("Failed to get storage permission.");
            return false;
        }
        
        return true;
    }

    private static bool CheckManageAllFilesPermission(JObject currentActivityObj)
    {
        if (ApiLevel < 30)
            return true; // This part of the API does not exist on Android versions below 11 (API level 30)

        const int MAX_WAIT = 30000; // in milliseconds

        JClass environment = JNI.FindClass("android/os/Environment");
        JClass uri = JNI.FindClass("android/net/Uri");
        JClass intent = JNI.FindClass("android/content/Intent");

        JMethodID isExternalStorageManagerMethodId = JNI.GetStaticMethodID(environment, "isExternalStorageManager", "()Z");
        bool isExternalStorageManager = JNI.CallStaticMethod<bool>(environment, isExternalStorageManagerMethodId);
        if (JNI.ExceptionCheck())
            return false;
            
        if (isExternalStorageManager)
            return true;
        
        using JString actionName = JNI.NewString("android.settings.MANAGE_APP_ALL_FILES_ACCESS_PERMISSION");
    
        using JString packageName = JNI.NewString($"package:{PackageName}");
    
        using JObject callStaticObjectMethod = JNI.CallStaticObjectMethod<JObject>(uri, JNI.GetStaticMethodID(uri, "parse", "(Ljava/lang/String;)Landroid/net/Uri;"), packageName);
        
        JMethodID intentConstructor = JNI.GetMethodID(intent, "<init>", "(Ljava/lang/String;Landroid/net/Uri;)V");
        using JObject initialIntent = JNI.NewObject<JObject>(intent, intentConstructor, actionName, callStaticObjectMethod);

        JMethodID addFlagsMethodId = JNI.GetMethodID(intent, "addFlags", "(I)Landroid/content/Intent;");
        int flag = 0x10000000; // FLAG_ACTIVITY_NEW_TASK
        using JObject flaggedIntent = JNI.CallObjectMethod<JObject>(initialIntent, addFlagsMethodId, new JValue(flag));
    
        JClass activityClass = JNI.GetObjectClass(currentActivityObj);
        JMethodID startActivityMethod = JNI.GetMethodID(activityClass, "startActivity", "(Landroid/content/Intent;)V");
        JNI.CallVoidMethod(currentActivityObj, startActivityMethod, new JValue(flaggedIntent));
    
        JNI.CheckExceptionAndThrow();
            
        // TODO: this shouldn't sleep in the main thread; not sure if there is a better method
        int totalWaitTime = 0;
        while (totalWaitTime < MAX_WAIT) {
            isExternalStorageManager = JNI.CallStaticMethod<bool>(environment, isExternalStorageManagerMethodId);
            if (JNI.ExceptionCheck())
                return false;

            if (isExternalStorageManager)
                return true;

            System.Threading.Thread.Sleep(250);
            totalWaitTime += 250;
        }

        Exports.AndroidLog("Timed out waiting for MANAGE_ALL_FILES permission, final check...");
        isExternalStorageManager = JNI.CallStaticMethod<bool>(environment, isExternalStorageManagerMethodId);
        if (JNI.ExceptionCheck())
            return false;

        if (isExternalStorageManager)
            return true;
        
        Exports.AndroidLog("Failed to get MANAGE_ALL_FILES permission after waiting.");
        return false;
    }

    private static bool EnsureStoragePermission()
    {
        if (ApiLevel is < 23 or >= 30)
            return true; // Granted at install below Android 6; Android 11+ uses MANAGE_EXTERNAL_STORAGE instead

        const int MAX_WAIT = 30000; // in milliseconds
        const int REQUEST_CODE = 0x4D4C;

        string[] permissions =
        [
            "android.permission.WRITE_EXTERNAL_STORAGE",
            "android.permission.READ_EXTERNAL_STORAGE"
        ];

        JClass unityPlayer = JNI.FindClass("com/unity3d/player/UnityPlayer");
        using JObject activity = JNI.GetStaticObjectField<JObject>(unityPlayer, JNI.GetStaticFieldID(unityPlayer, "currentActivity", "Landroid/app/Activity;"));
        JClass activityClass = JNI.FindClass("android/app/Activity");
        JMethodID checkSelfPermission = JNI.GetMethodID(activityClass, "checkSelfPermission", "(Ljava/lang/String;)I");

        if (!HasPermissions())
        {
            using JObjectArray<JString> permissionArray = JNI.NewObjectArray<JString>(permissions.Length, JNI.FindClass("java/lang/String"));
            for (int i = 0; i < permissions.Length; i++)
            {
                using JString permission = JNI.NewString(permissions[i]);
                permissionArray[i] = permission;
            }

            JMethodID requestPermissions = JNI.GetMethodID(activityClass, "requestPermissions", "([Ljava/lang/String;I)V");
            JNI.CallVoidMethod(activity, requestPermissions, new JValue(permissionArray), new JValue(REQUEST_CODE));
            JNI.CheckExceptionAndThrow();
        }

        // The result callback needs the main thread, which we're blocking, so poll instead.
        // Storage can also take a moment to become writable after the grant.
        for (int waited = 0; waited < MAX_WAIT; waited += 250)
        {
            if (HasPermissions() && CanWriteDataDir())
                return true;

            System.Threading.Thread.Sleep(250);
        }

        Exports.AndroidLog(HasPermissions()
            ? $"Storage permission is granted, but {Exports.DataDir} is not writable."
            : "Storage permission was not granted in time.");
        return false;

        bool HasPermissions()
        {
            foreach (string name in permissions)
            {
                using JString permission = JNI.NewString(name);
                int result = JNI.CallMethod<int>(activity, checkSelfPermission, new JValue(permission));
                JNI.CheckExceptionAndThrow();
                if (result != 0) // PERMISSION_GRANTED
                    return false;
            }

            return true;
        }
    }

    private static bool CanWriteDataDir()
    {
        try
        {
            Directory.CreateDirectory(Exports.DataDir);
            string probe = Path.Combine(Exports.DataDir, ".write_test");
            File.WriteAllText(probe, "");
            File.Delete(probe);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
    
    public static DateTimeOffset GetApkModificationDate()
    { 
        var assetBytes = APKAssetManager.GetAssetBytes("melon_patch_date.txt");
        string assetContent = Encoding.UTF8.GetString(assetBytes);
    
        // Now parse the string content into an RFC 3339 DateTime
        // RFC 3339 is essentially ISO 8601, so DateTime.Parse can handle it.
        if (DateTimeOffset.TryParse(assetContent, out DateTimeOffset date))
            return date;
    
        return default;
    }
}
#endif