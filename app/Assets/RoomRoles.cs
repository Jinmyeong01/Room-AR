using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.UIElements;
#if UNITY_EDITOR_OSX || UNITY_STANDALONE_OSX
using System.Diagnostics;
#endif

public partial class RoomPrototype
{
    const int RoleChoiceScreen = 0, SellerScreen = 17;

    string BuyerPhotoOwner(string endpoint)
    {
        string scope = new Uri(endpoint).GetLeftPart(UriPartial.Authority);
#if UNITY_EDITOR_OSX || UNITY_STANDALONE_OSX
        if (endpoint == localSellerUrl) scope = "desktop";
#endif
        string key = "RoomRegistry.PhotoOwner." + scope;
        string value = PlayerPrefs.GetString(key, "");
        if (System.Text.RegularExpressions.Regex.IsMatch(value, "^[a-f0-9]{64}$")) return value;
        using var rng = System.Security.Cryptography.RandomNumberGenerator.Create();
        var bytes = new byte[32];
        rng.GetBytes(bytes);
        value = BitConverter.ToString(bytes).Replace("-", "").ToLowerInvariant();
        PlayerPrefs.SetString(key, value);
        PlayerPrefs.Save();
        return value;
    }

    void BuyerPhotoEntry(VisualElement parent)
    {
        var open = new Button { text = "사진으로 가구 만들기", name = "buyer-photo-entry" };
        open.AddToClassList("action");
        open.AddToClassList("secondary");
        parent.Add(open);
        open.clicked += async () => {
            open.SetEnabled(false);
            try {
                string endpoint = await SellerEndpoint(CancellationToken.None);
                if (open.panel == null) return;
                string url = endpoint + "/buyer/photo#owner=" + BuyerPhotoOwner(endpoint);
#if UNITY_STANDALONE_OSX && !UNITY_EDITOR
                if (!RoomBuyerMacReview.Open(url)) throw new InvalidOperationException("사진 검토 창을 열 수 없습니다. 앱 창을 선택한 뒤 다시 눌러 주세요.");
#elif (UNITY_IOS || UNITY_ANDROID) && !UNITY_EDITOR
                if (!RoomBuyerMobileReview.Open(url)) throw new InvalidOperationException("이 기기에서 사진 검토 창을 열 수 없습니다.");
#else
                Application.OpenURL(url);
#endif
            } catch (Exception e) {
                if (open.panel != null) PlacementNotice(e.Message);
            } finally { if (open.panel != null) open.SetEnabled(true); }
        };
    }

    void DrawRoleChoice()
    {
        Label(body, "어떻게 이용할까요?", "hero-title");
        Action(body, "구매자", () => Go(1), "primary");
        Label(body, "내 방에 가구를 배치하고 휴대폰 카메라로 확인합니다.", "meta");
        Action(body, "판매자", () => Go(SellerScreen), "secondary");
        Label(body, "상품 옵션·사진·치수를 등록하고 3D 모델을 검토합니다.", "meta");
    }

    bool UseSellerRegistry {
        get {
            if (!string.IsNullOrEmpty(RoomRegistrySettings.BaseUrl)) return true;
#if UNITY_EDITOR_OSX || UNITY_STANDALONE_OSX
            return File.Exists(SellerDatabase);
#else
            return false;
#endif
        }
    }

    void DrawSellerEntry()
    {
        Label(body, "상품 등록", "hero-title");
        Text("등록할 옵션의 상품 링크를 준비하세요. 판매 페이지에서 사진과 조립 후 폭·깊이·높이를 가져오고, 빠진 값은 제원표나 실측값으로 채웁니다.");
        Text("브라우저에서 초안을 저장하고 해당 옵션의 3D 모델을 확인해 공개하면 구매자가 해당 가구 종류 목록에서 찾아 배치할 수 있습니다.");
        var info = Label(body, "", "note");
        var open = new Button { text = "판매자 등록 화면 열기" };
        open.AddToClassList("action"); open.AddToClassList("primary"); body.Add(open);
#if UNITY_EDITOR_OSX || UNITY_STANDALONE_OSX
        if (string.IsNullOrEmpty(RoomRegistrySettings.BaseUrl)) {
            info.text = "이 Mac에서 등록합니다. 등록 화면을 열면 판매자 키가 클립보드에 복사됩니다.";
        } else
#endif
        info.text = "연결할 등록 서버의 주소와 발급받은 판매자 키를 사용하세요.";
        open.clicked += async () => {
            open.SetEnabled(false);
            try {
                string endpoint = await SellerEndpoint(CancellationToken.None);
                if (open.panel == null) return;
#if UNITY_EDITOR_OSX || UNITY_STANDALONE_OSX
                if (endpoint == localSellerUrl) GUIUtility.systemCopyBuffer = localSellerKey;
#endif
                Application.OpenURL(endpoint + "/seller");
            } catch (Exception e) { if (open.panel != null) info.text = e.Message; }
            finally { if (open.panel != null) open.SetEnabled(true); }
        };
        AddRegistrySettings(body);
    }

    async Task<string> SellerEndpoint(CancellationToken token)
    {
        string endpoint = RoomRegistrySettings.BaseUrl;
        if (!string.IsNullOrEmpty(endpoint) && RoomRegistrySettings.IsValid(endpoint)) return endpoint.TrimEnd('/');
#if UNITY_EDITOR_OSX || UNITY_STANDALONE_OSX
        if (string.IsNullOrEmpty(endpoint)) return await LocalSellerEndpoint(token, SellerDatabase);
#else
        await Task.CompletedTask;
#endif
        throw new InvalidOperationException("서버 연결 설정에서 판매자 등록 서버 주소를 저장해 주세요.");
    }

#if UNITY_EDITOR_OSX || UNITY_STANDALONE_OSX
    readonly SemaphoreSlim sellerStart = new SemaphoreSlim(1);
    Process localSeller;
    string localSellerUrl, localSellerKey;
    string SellerDatabase => Path.Combine(Application.persistentDataPath, "SellerRegistry", "products.sqlite3");

    async Task<string> LocalSellerEndpoint(CancellationToken token, string database)
    {
        await sellerStart.WaitAsync(token);
        try {
            if (phoneClosed) throw new OperationCanceledException();
            if (localSeller != null && !localSeller.HasExited && localSellerUrl != null) return localSellerUrl;
            CloseSellerService();
            var folder = Path.GetDirectoryName(PhoneScript());
            if (!File.Exists(Path.Combine(folder, "desktop_registry.py")))
                throw new FileNotFoundException("판매자 등록 서버 파일을 찾을 수 없습니다.");
            string python = Array.Find(new[] { "/opt/homebrew/bin/python3", "/usr/local/bin/python3", "/usr/bin/python3" }, File.Exists);
            if (python == null) throw new FileNotFoundException("판매자 데모를 사용하려면 Mac에 Python 3을 설치해 주세요.");
            var info = new ProcessStartInfo(python, "-I -B -u -c \"import sys;sys.path.insert(0,'.');import runpy;runpy.run_module('desktop_registry',run_name='__main__')\"") {
                WorkingDirectory = folder, UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true
            };
            localSellerKey = Guid.NewGuid().ToString("N");
            info.EnvironmentVariables["ROOM_AR_SELLER_TOKEN"] = localSellerKey;
            info.EnvironmentVariables["ROOM_AR_SELLER_DB"] = database;
            localSeller = Process.Start(info);
            var line = localSeller.StandardOutput.ReadLineAsync();
            if (await Task.WhenAny(line, Task.Delay(10000, token)) != line) {
                token.ThrowIfCancellationRequested();
                throw new IOException("판매자 등록 서버가 응답하지 않습니다. 다시 열어 주세요.");
            }
            token.ThrowIfCancellationRequested();
            if (!int.TryParse(await line, out int port) || port < 1 || port > 65535 || phoneClosed)
                throw new IOException("판매자 등록 서버를 시작할 수 없습니다.");
            return localSellerUrl = "http://127.0.0.1:" + port;
        } catch { CloseSellerService(); throw; }
        finally { sellerStart.Release(); }
    }

    void CloseSellerService()
    {
        if (localSeller != null) {
            try { if (!localSeller.HasExited) localSeller.Kill(); } catch (InvalidOperationException) { }
            localSeller.Dispose(); localSeller = null;
        }
        localSellerUrl = null; localSellerKey = null;
    }
#endif
}
