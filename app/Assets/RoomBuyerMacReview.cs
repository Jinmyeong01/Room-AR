using System;
using System.IO;
using System.Runtime.InteropServices;
using UnityEngine;

public static class RoomBuyerMacReview
{
#if UNITY_STANDALONE_OSX && !UNITY_EDITOR
    const string LibSystem = "/usr/lib/libSystem.B.dylib";
    [DllImport(LibSystem)] static extern IntPtr dlopen(string path, int flags);
    [DllImport(LibSystem)] static extern IntPtr dlsym(IntPtr handle, string symbol);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    delegate int Present([MarshalAs(UnmanagedType.LPUTF8Str)] string url);

    // AppKit and WebKit can retain delegates while the sheet is on screen.
    static IntPtr library;
    static Present present;
#endif
    public static bool Open(string url)
    {
#if UNITY_STANDALONE_OSX && !UNITY_EDITOR
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.UserInfo.Length != 0 ||
            uri.Query.Length != 0 || uri.AbsolutePath != "/buyer/photo") return false;
        if (!(uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback) &&
            !RoomRegistrySettings.IsValid(uri.GetLeftPart(UriPartial.Authority))) return false;
        if (present == null) {
            string path = Path.Combine(Application.dataPath, "PlugIns", "RoomBuyerReview.dylib");
            if (library == IntPtr.Zero) library = dlopen(path, 5); // RTLD_LAZY | RTLD_LOCAL
            if (library == IntPtr.Zero) return false;
            var symbol = dlsym(library, "RoomAROpenBuyerReviewMac");
            if (symbol == IntPtr.Zero) return false;
            present = Marshal.GetDelegateForFunctionPointer<Present>(symbol);
        }
        return present(uri.AbsoluteUri) == 1;
#else
        return false;
#endif
    }
}
