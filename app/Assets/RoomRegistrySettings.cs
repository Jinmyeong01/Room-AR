using System;
using System.Net;
using System.Net.Sockets;
using UnityEngine;
using UnityEngine.UIElements;

public static class RoomRegistrySettings
{
    const string Preference = "RoomRegistry.BaseUrl";
    [Serializable] sealed class Configuration { public string baseUrl = ""; }

    public static string BaseUrl {
        get {
            if (PlayerPrefs.HasKey(Preference)) return PlayerPrefs.GetString(Preference);
#if UNITY_EDITOR
            string editorOverride = Environment.GetEnvironmentVariable("ROOM_AR_REGISTRY_URL");
            if (!string.IsNullOrWhiteSpace(editorOverride)) return editorOverride.Trim();
#endif
            var asset = Resources.Load<TextAsset>("RoomRegistry");
            return asset == null ? "" : JsonUtility.FromJson<Configuration>(asset.text)?.baseUrl?.Trim() ?? "";
        }
    }

    static bool LocalAddress(Uri uri)
    {
        if (uri.IsLoopback) return true;
        if (!IPAddress.TryParse(uri.DnsSafeHost, out var ip)) return false;
        if (ip.AddressFamily == AddressFamily.InterNetworkV6) return ip.IsIPv6LinkLocal || (ip.GetAddressBytes()[0] & 0xfe) == 0xfc;
        var bytes = ip.GetAddressBytes();
        return bytes[0] == 10 || bytes[0] == 192 && bytes[1] == 168 || bytes[0] == 172 && bytes[1] >= 16 && bytes[1] <= 31;
    }

    public static bool IsValid(string value)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) ||
            uri.UserInfo.Length > 0 || uri.Query.Length > 0 || uri.Fragment.Length > 0 || uri.AbsolutePath != "/")
            return false;
        return uri.Scheme == "https" ||
               (Application.isEditor || Debug.isDebugBuild) && uri.Scheme == "http" && LocalAddress(uri);
    }

    public static bool TrySetBaseUrl(string value, out string error)
    {
        value = (value ?? "").Trim();
        if (value.Length > 0 && !IsValid(value)) {
            error = "서버의 HTTPS 주소를 입력해 주세요. 개발 빌드에서는 로컬 IP의 HTTP 주소도 사용할 수 있습니다.";
            return false;
        }
        PlayerPrefs.SetString(Preference, value.TrimEnd('/'));
        PlayerPrefs.Save();
        error = null;
        return true;
    }
}

public partial class RoomPrototype
{
    void AddRegistrySettings(VisualElement parent)
    {
        var foldout = new Foldout { text = "서버 연결 설정", value = false };
        if (screen == 3) foldout.AddToClassList("outlined-settings");
        parent.Add(foldout);
        var address = new TextField("서버 주소") { value = RoomRegistrySettings.BaseUrl };
        address.AddToClassList("input");
        foldout.Add(address);
#if UNITY_EDITOR_OSX || UNITY_STANDALONE_OSX
        Label(foldout, "주소를 비워 두면 이 Mac에서 상품을 등록하고 번들 가구와 공개한 상품을 찾을 수 있습니다.", "meta");
#else
        Label(foldout, screen == SellerScreen ? "판매자 등록 서버의 HTTPS 주소를 입력하세요." : "주소를 비워 두면 기기에 포함된 카탈로그를 사용합니다.", "meta");
#endif
        var feedback = Label(foldout, "", "note");
        Action(foldout, "주소 저장", () => {
            if (!RoomRegistrySettings.TrySetBaseUrl(address.value, out var error)) { feedback.text = error; return; }
            message = "서버 연결 설정을 저장했습니다.";
            Draw();
        }, "secondary");
    }
}
