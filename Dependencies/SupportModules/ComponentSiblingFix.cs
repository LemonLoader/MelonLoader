using System;
using UnityEngine;

#if SM_Il2Cpp
using System.Runtime.InteropServices;
using Il2CppInterop.Runtime;
#else
using System.Linq;
using System.Reflection;
#endif

namespace MelonLoader.Support
{
    internal static class ComponentSiblingFix
    {
        private static bool _failure;

#if SM_Il2Cpp
        private delegate void SetAsLastSiblingDelegate(IntPtr transformptr);

        // Unity 6 renamed the icall, and it takes the native object instead of the Il2Cpp one
        private static bool _usesNativePtr;
#else
        private static MethodInfo _methodInfo;
        private delegate void SetAsLastSiblingDelegate(Transform obj);
#endif

        private static SetAsLastSiblingDelegate _method;

        internal static void SetAsLastSibling(Component obj)
        {
            if (_failure = !FindMethod())
                return;
            _failure = !InvokeMethod(obj);
        }

        private static void LogError(string cat, Exception ex)
        {
            MelonLogger.Warning($"Exception while {cat}: {ex}");
            MelonLogger.Warning("Melon Events might run before some MonoBehaviour Events");
        }

        private static bool FindMethod()
        {
            if (_failure)
                return false;

            try
            {
#if SM_Il2Cpp
                if (_method != null)
                    return true;

                IntPtr icall = IL2CPP.il2cpp_resolve_icall("UnityEngine.Transform::SetAsLastSibling");
                if (icall == IntPtr.Zero)
                {
                    icall = IL2CPP.il2cpp_resolve_icall("UnityEngine.Transform::SetAsLastSibling_Injected");
                    _usesNativePtr = true;
                }
                if (icall == IntPtr.Zero)
                    throw new Exception("Unable to find Internal Call for UnityEngine.Transform::SetAsLastSibling");

                _method = Marshal.GetDelegateForFunctionPointer<SetAsLastSiblingDelegate>(icall);
#else
                _methodInfo = typeof(Transform).GetMethods(BindingFlags.Public | BindingFlags.Instance).FirstOrDefault(x => (
                    (x.Name == nameof(SetAsLastSibling))
                    && (x.GetParameters().Count() == 0)));
                if (_methodInfo == null)
                    throw new Exception("Unable to find Method for UnityEngine.Transform::SetAsLastSibling");

                _method = (SetAsLastSiblingDelegate)Delegate.CreateDelegate(typeof(SetAsLastSiblingDelegate), _methodInfo);
#endif
            }
            catch (Exception ex)
            {
                LogError("Getting UnityEngine.Transform::SetAsLastSibling", ex);
                return false;
            }

            return true;
        }

#if SM_Il2Cpp
        private static IntPtr GetPointer(Transform transform)
        {
            if (!_usesNativePtr)
                return IL2CPP.Il2CppObjectBaseToPtrNotNull(transform);

            IntPtr nativePtr = GetNativePointer(transform);
            if (nativePtr == IntPtr.Zero)
                throw new Exception("The Transform has no native object");
            return nativePtr;
        }

        private static IntPtr GetNativePointer(Transform transform) => transform.m_CachedPtr;
#endif

        private static bool InvokeMethod(Component obj)
        {
            if (_failure || (_method == null))
                return false;

            try
            {
#if SM_Il2Cpp
                _method(GetPointer(obj.transform));
                _method(GetPointer(obj.gameObject.transform));
#else
                _method(obj.transform);
                _method(obj.gameObject.transform);
#endif
            }
            catch (Exception ex)
            {
                LogError("Invoking UnityEngine.Transform::SetAsLastSibling", ex);
                return false;
            }

            return true;
        }
    }
}
