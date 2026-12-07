using System;
using System.Runtime.InteropServices;
using UnityEngine;

public static class RoomBuyerMobileReview
{
    public static bool Open(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
            uri.AbsolutePath != "/buyer/photo" || uri.UserInfo.Length != 0 || uri.Query.Length != 0 ||
            !RoomRegistrySettings.IsValid(uri.GetLeftPart(UriPartial.Authority))) return false;

#if UNITY_IOS && !UNITY_EDITOR
        return RoomAROpenBuyerReview(uri.AbsoluteUri) == 1;
#elif UNITY_ANDROID && !UNITY_EDITOR
        try {
            using var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
            using var activity = player.GetStatic<AndroidJavaObject>("currentActivity");
            using var browser = new AndroidJavaClass("com.roomar.demo.RoomBuyerReview");
            return browser.CallStatic<bool>("open", activity, uri.AbsoluteUri);
        } catch (AndroidJavaException) {
            // Android exception messages can contain the URL's private owner fragment.
            return false;
        }
#else
        return false;
#endif
    }

#if UNITY_IOS && !UNITY_EDITOR
    [DllImport("__Internal")]
    static extern int RoomAROpenBuyerReview(string url);
#endif
}
