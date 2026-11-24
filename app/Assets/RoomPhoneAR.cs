using UnityEngine;
using UnityEngine.UIElements;
#if UNITY_EDITOR_OSX || UNITY_STANDALONE_OSX
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
#endif

public partial class RoomPrototype
{
#if UNITY_EDITOR || UNITY_STANDALONE
    void PhoneARHandoffUI()
    {
#if UNITY_EDITOR_OSX || UNITY_STANDALONE_OSX
        if (selected < 0 || selected >= data.furniture.Count || data.furniture[selected].removed)
            selected = data.furniture.FindIndex(f => !f.removed);
        if (selected < 0) {
            Label(body, "먼저 방에 가구를 추가한 뒤 AR로 확인을 눌러 주세요.", "note");
            return;
        }
        var item = data.furniture[selected];
        Label(body, item.name, "section-title");
        var note = Label(body, "휴대폰에서 열 수 있는 QR 코드를 준비하고 있습니다.", "note");
        var picture = new Image { scaleMode = ScaleMode.ScaleToFit, name = "phone-ar-qr" };
        picture.style.width = 204;
        picture.style.height = 204;
        picture.style.alignSelf = Align.Center;
        picture.style.display = DisplayStyle.None;
        body.Add(picture);
        var links = Box(body, "phone-ar-links");
        var stop = new CancellationTokenSource();
        var token = stop.Token;
        Texture2D qr = null;
        picture.RegisterCallback<DetachFromPanelEvent>(_ => {
            stop.Cancel();
            if (qr != null) Destroy(qr);
        });
        async void Load()
        {
            try {
                await EnsurePhoneRelay(token);
                token.ThrowIfCancellationRequested();
                // Rebuild has now populated the displayed model hierarchy, including custom furniture.
                var request = new PhoneSubmission {
                    name = item.name, widthMm = Mathf.RoundToInt(item.w * 1000),
                    depthMm = Mathf.RoundToInt(item.d * 1000), heightMm = Mathf.RoundToInt(item.h * 1000),
                    meshBase64 = Convert.ToBase64String(PhoneMesh(item))
                };
                string json = JsonUtility.ToJson(request);
                using var post = new HttpRequestMessage(HttpMethod.Post, relayBase + "/api/ar/handoff");
                post.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", relayKey);
                post.Content = new StringContent(json, Encoding.UTF8, "application/json");
                using var response = await phoneHttp.SendAsync(post, token);
                var reply = JsonUtility.FromJson<PhoneReply>(await response.Content.ReadAsStringAsync());
                token.ThrowIfCancellationRequested();
                if (!response.IsSuccessStatusCode || reply == null || !Uri.TryCreate(reply.url, UriKind.Absolute, out var landing))
                    throw new InvalidOperationException(reply?.error ?? "휴대폰 주소를 만들 수 없습니다.");
                string localPath = landing.AbsolutePath;
                async Task ShowQR(string suffix, string text) {
                    using var fetched = await phoneHttp.GetAsync(relayBase + localPath + suffix, token);
                    fetched.EnsureSuccessStatusCode();
                    var png = await fetched.Content.ReadAsByteArrayAsync();
                    token.ThrowIfCancellationRequested();
                    if (qr == null) qr = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                    if (!ImageConversion.LoadImage(qr, png)) throw new IOException("QR 이미지를 읽을 수 없습니다.");
                    qr.filterMode = FilterMode.Point; picture.image = qr;
                    picture.style.display = DisplayStyle.Flex; note.text = text;
                }
                string wifiHint = reply.usbOnly ? "Mac의 Wi-Fi 주소가 없습니다. Android USB 포트 전달을 설정해 연결하거나 Wi-Fi를 연결한 뒤 다시 열어 주세요."
                    : "이 Mac과 같은 Wi-Fi에서 휴대폰 카메라로 QR을 스캔하세요. 가구 한 개를 실제 크기로 표시합니다.";
                await ShowQR("/qr.png", wifiHint);
                Action(links, "휴대폰 링크 복사", () => { GUIUtility.systemCopyBuffer = reply.url; note.text = "휴대폰에서 열 수 있는 주소를 복사했습니다."; }, "secondary");
                var usb = new Foldout { text = "Android USB 연결", value = false }; links.Add(usb);
                Label(usb, "Android에서 Chrome 포트 전달을 설정하면 USB로도 카메라 AR을 열 수 있습니다. Mac과 휴대폰의 포트는 " + landing.Port + "입니다.", "meta");
                bool usbMode = false;
                var change = new Button(); change.text = "Android USB용 QR 표시"; usb.Add(change);
                change.clicked += async () => {
                    change.SetEnabled(false);
                    try {
                        usbMode = !usbMode;
                        await ShowQR(usbMode ? "/usb-qr.png" : "/qr.png", usbMode
                            ? "Android의 USB 포트 전달을 설정한 뒤 이 QR을 스캔하세요." : wifiHint);
                        change.text = usbMode ? "Wi-Fi QR 다시 표시" : "Android USB용 QR 표시";
                    } catch (OperationCanceledException) { }
                    catch (Exception ex) { if (!token.IsCancellationRequested) note.text = ex.Message; }
                    finally { if (!token.IsCancellationRequested) change.SetEnabled(true); }
                };
            } catch (OperationCanceledException) { }
            catch (Exception ex) {
                if (!token.IsCancellationRequested) {
                    note.text = "휴대폰 연결을 준비하지 못했습니다. " + ex.Message;
                    Action(links, "다시 연결", Draw, "secondary");
                }
            }
        }
        picture.schedule.Execute(Load);
#else
        Label(body, "지원 휴대폰에서 Room-AR 앱을 열고 가구를 선택한 뒤 AR로 확인을 눌러 주세요.", "note");
#endif
    }
#endif

#if UNITY_EDITOR_OSX || UNITY_STANDALONE_OSX
    [Serializable] sealed class PhoneSubmission { public string name, meshBase64; public int widthMm, depthMm, heightMm; }
    [Serializable] sealed class PhoneReply { public string url = "", error = ""; public bool usbOnly = false; }
    readonly SemaphoreSlim relayStart = new SemaphoreSlim(1);
    static readonly HttpClient phoneHttp = new HttpClient(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false })
    { Timeout = TimeSpan.FromSeconds(30) };
    Process relay;
    string relayBase, relayKey;
    bool phoneClosed;

    static string PhoneScript() {
#if UNITY_EDITOR
        string app = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
        string configured = Environment.GetEnvironmentVariable("ROOM_AR_PHONE_RESOURCES");
        if (!string.IsNullOrEmpty(configured)) return Path.Combine(configured, "phone_ar.py");
        string local = Path.Combine(app, "..", "server", "phone_ar.py");
        if (File.Exists(local)) return local;
        return Path.Combine(app, "Tools", "phone-relay", "phone_ar.py");
#else
        return Path.Combine(Application.streamingAssetsPath, "PhoneAR", "phone_ar.py");
#endif
    }

    async Task EnsurePhoneRelay(CancellationToken token)
    {
        await relayStart.WaitAsync(token);
        try {
            if (phoneClosed) throw new OperationCanceledException();
            if (relay != null && !relay.HasExited && relayBase != null) return;
            StopRelay();
            string script = PhoneScript();
            if (!File.Exists(script)) throw new FileNotFoundException("데모에 포함된 휴대폰 연결 파일을 찾을 수 없습니다.");
            string python = Array.Find(new[] { "/opt/homebrew/bin/python3", "/usr/local/bin/python3", "/usr/bin/python3" }, File.Exists);
            if (python == null) throw new FileNotFoundException("Mac에 Python 3을 설치한 뒤 다시 열어 주세요.");
            relayKey = Guid.NewGuid().ToString("N");
            var info = new ProcessStartInfo(python, "-I -B -u -c \"import runpy,sys;sys.path.insert(0,'.');runpy.run_path('phone_ar.py',run_name='__main__')\" --standalone") {
                WorkingDirectory = Path.GetDirectoryName(script), UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true
            };
            info.EnvironmentVariables["ROOM_AR_HANDOFF_KEY"] = relayKey;
            relay = Process.Start(info);
            var lineTask = relay.StandardOutput.ReadLineAsync();
            if (await Task.WhenAny(lineTask, Task.Delay(12000, token)) != lineTask) {
                token.ThrowIfCancellationRequested(); throw new IOException("로컬 AR 서버 시작 시간이 초과됐습니다.");
            }
            string line = await lineTask;
            token.ThrowIfCancellationRequested();
            if (line == null || !line.StartsWith("ROOM_AR_PORT=", StringComparison.Ordinal) ||
                !int.TryParse(line.Substring(13), out int port) || port < 1 || port > 65535)
                throw new IOException("로컬 AR 서버를 시작할 수 없습니다. Python 3 설치와 로컬 네트워크 접근을 확인해 주세요.");
            relayBase = "http://127.0.0.1:" + port;
        } catch { StopRelay(); throw; }
        finally { relayStart.Release(); }
    }

    byte[] PhoneMesh(FurnitureData item)
    {
        int index = modelIndices.IndexOf(data.furniture.IndexOf(item));
        if (index < 0) throw new InvalidDataException("선택한 가구가 방에서 제거되었습니다.");
        Transform model = models[index].transform;
        var product = PlacedProduct(item);
        if (product != null && product.HasVisualMesh && model.Find("Visual mesh") != null)
            return FurnitureVisualMeshes.ReadSource(product);
        var vertices = new List<Vector3>();
        var triangles = new List<int>();
        foreach (var part in model.GetComponentsInChildren<MeshFilter>(true)) {
            var mesh = part.sharedMesh;
            if (mesh == null) continue;
            int first = vertices.Count;
            var relative = model.worldToLocalMatrix * part.transform.localToWorldMatrix;
            foreach (var v in mesh.vertices) vertices.Add(relative.MultiplyPoint3x4(v));
            foreach (int i in mesh.triangles) triangles.Add(first + i);
        }
        if (triangles.Count == 0) throw new InvalidDataException("표시할 가구 메시가 없습니다.");
        using var buffer = new MemoryStream();
        using var writer = new BinaryWriter(buffer);
        writer.Write(0x31564d52); writer.Write(vertices.Count); writer.Write(triangles.Count / 3);
        foreach (var v in vertices) { writer.Write(v.x); writer.Write(v.y); writer.Write(v.z); }
        foreach (int i in triangles) writer.Write(i);
        return buffer.ToArray();
    }

    void StopRelay()
    {
        if (relay != null) {
            try { if (!relay.HasExited) relay.Kill(); } catch (InvalidOperationException) { }
            finally { relay.Dispose(); relay = null; }
        }
        relayBase = null; relayKey = null;
    }
    void OnApplicationQuit() { phoneClosed = true; StopRelay(); }
#endif
}
