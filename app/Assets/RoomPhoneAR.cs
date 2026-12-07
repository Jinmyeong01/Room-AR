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
        bool layout = !singleFurnitureAR;
        int count = data.furniture.FindAll(f => !f.removed).Count;
        if (count == 0) {
            Label(body, "먼저 방에 가구를 추가한 뒤 AR로 확인을 눌러 주세요.", "note");
            return;
        }
        FurnitureData item = null;
        if (!layout) {
            if (selected < 0 || selected >= data.furniture.Count || data.furniture[selected].removed)
                selected = data.furniture.FindIndex(f => !f.removed);
            item = data.furniture[selected];
        }
        Label(body, layout ? $"가구 배치 · {count}개" : item.name, "section-title");
        if (layout)
            Label(body, "바닥에 배치의 중심을 맞추세요. 등록한 간격과 방향대로 가구가 함께 나타납니다.", "meta");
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
                var request = layout ? PhoneLayoutSubmission() : new PhoneSubmission {
                    name = item.name, widthMm = Mathf.RoundToInt(item.w * 1000),
                    depthMm = Mathf.RoundToInt(item.d * 1000), heightMm = Mathf.RoundToInt(item.h * 1000),
                    modelCredit = PlacedProduct(item)?.modelCredit,
                    appearance = PhoneColors.ForProduct(PlacedProduct(item)),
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
                string wifiHint = "이 Mac과 같은 Wi-Fi에서 휴대폰 카메라로 QR을 스캔하세요. " +
                    (layout ? "가구 배치 전체를 실제 크기로 표시합니다." : "가구 한 개를 실제 크기로 표시합니다.");
                if (layout && count > 1 && !(request is PhoneLayoutRequest))
                    wifiHint += " 이 배치는 크기가 커서 가구를 묶음으로 다룹니다.";
                bool usbMode = false;
                if (reply.usbOnly)
                    note.text = "휴대폰에서 접속할 Mac의 Wi-Fi 주소를 찾지 못했습니다. 두 기기를 같은 Wi-Fi에 연결하고 다시 확인하세요.";
                else
                    await ShowQR("/qr.png", wifiHint);
                var copy = Action(links, "휴대폰 링크 복사", () => {
                    GUIUtility.systemCopyBuffer = usbMode ? reply.androidUsbUrl : reply.url;
                    note.text = usbMode ? "Android USB용 주소를 복사했습니다." : "같은 Wi-Fi에서 열 수 있는 주소를 복사했습니다.";
                }, "secondary");
                if (reply.usbOnly) copy.style.display = DisplayStyle.None;
                Action(links, "Wi-Fi 연결 다시 확인", Draw, "secondary");
                var usb = new Foldout { text = "Android USB 연결", value = false }; links.Add(usb);
                Label(usb, "Android에서 Chrome 포트 전달을 설정하면 USB로도 카메라 AR을 열 수 있습니다. Mac과 휴대폰의 포트는 " + landing.Port + "입니다.", "meta");
                var change = new Button(); change.text = "Android USB용 QR 표시"; usb.Add(change);
                change.clicked += async () => {
                    change.SetEnabled(false);
                    try {
                        bool showUsb = !usbMode;
                        await ShowQR(showUsb ? "/usb-qr.png" : "/qr.png", showUsb
                            ? "Android의 USB 포트 전달을 설정한 뒤 이 QR을 스캔하세요." : wifiHint);
                        usbMode = showUsb;
                        copy.text = usbMode ? "Android USB 링크 복사" : "휴대폰 링크 복사";
                        copy.style.display = DisplayStyle.Flex;
                        change.text = usbMode ? "Wi-Fi QR 다시 표시" : "Android USB용 QR 표시";
                        if (reply.usbOnly) change.style.display = DisplayStyle.None;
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
    [Serializable] class PhoneSubmission { public string name, meshBase64, modelCredit; public int widthMm, depthMm, heightMm; public PhoneColors appearance; }
    [Serializable] sealed class PhoneColors {
        public string[] palette;
        public string faceMaterials;
        public static PhoneColors ForProduct(CatalogItem product)
        {
            if (product != null && product.TryGetModelColor(out _))
                return new PhoneColors { palette = new[] { product.modelColor }, faceMaterials = "" };
            var entry = product == null ? null : FurnitureAppearance.ForMesh(product.visualMeshSha256);
            return new PhoneColors {
                palette = entry == null ? new[] { "#8c9187" } : Array.ConvertAll(entry.Colors, color => "#" + ColorUtility.ToHtmlStringRGB(color)),
                faceMaterials = entry?.FaceMaterials == null ? "" : Convert.ToBase64String(entry.FaceMaterials)
            };
        }
    }
    [Serializable] sealed class PhoneLayoutRequest : PhoneSubmission { public PhoneLayout layout; }
    [Serializable] sealed class PhoneLayout { public PhoneLayoutItem[] items; public PhoneFloor floor; }
    [Serializable] sealed class PhoneLayoutItem {
        public string name;
        public int firstTriangle, triangleCount;
        public float x, z, yaw, width, depth;
    }
    [Serializable] struct PhonePoint { public float x, z; }
    [Serializable] struct PhoneRect { public float x, z, width, depth; }
    [Serializable] sealed class PhoneFloor { public PhonePoint[] outline; public PhoneRect[] rects; }
    [Serializable] sealed class PhoneReply { public string url = "", androidUsbUrl = "", error = ""; public bool usbOnly = false; }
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
        AppendPhoneModel(model, model, vertices, triangles);
        return EncodePhoneMesh(vertices, triangles, Vector3.zero);
    }

    PhoneSubmission PhoneLayoutSubmission()
    {
        if (HasFurnitureOverlap())
            throw new InvalidDataException("배치 편집에서 겹친 가구를 빈자리로 옮긴 뒤 다시 시도해 주세요.");
        var vertices = new List<Vector3>();
        var triangles = new List<int>();
        var credits = new SortedSet<string>(StringComparer.Ordinal);
        var instances = new List<PhoneLayoutItem>();
        var palette = new List<string>();
        var faceSlots = new List<byte>();
        int count = 0;
        for (int i = 0; i < data.furniture.Count; i++) {
            var item = data.furniture[i];
            if (item.removed) continue;
            if (count >= modelIndices.Count || modelIndices[count] != i || count >= models.Count || models[count] == null)
                throw new InvalidDataException(item.name + "의 배치가 준비되지 않았습니다. 편집 화면에서 다시 시도해 주세요.");
            Transform model = models[count].transform;
            var product = PlacedProduct(item);
            if (!string.IsNullOrEmpty(product?.modelCredit)) credits.Add(product.modelCredit);
            if (product?.HasVisualMesh == true && model.Find("Visual mesh") == null)
                throw new InvalidDataException(item.name + "의 3D 모델을 불러오지 못했습니다.");
            int first = triangles.Count / 3;
            var appearance = product == null ? null : FurnitureAppearance.ForMesh(product.visualMeshSha256);
            if (appearance != null && appearance.FaceMaterials != null) {
                // The Unity renderer can regroup faces by material. Use source face order for the wire palette.
                AppendOriginalPhoneMesh(product, model.Find("Visual mesh"), world, vertices, triangles);
            } else {
                AppendPhoneModel(model, world, vertices, triangles);
            }
            var colors = PhoneColors.ForProduct(product).palette;
            var remap = Array.ConvertAll(colors, color => {
                int slot = palette.IndexOf(color);
                if (slot < 0) { slot = palette.Count; palette.Add(color); }
                return checked((byte)slot);
            });
            int faces = triangles.Count / 3 - first;
            var materialIds = product != null && product.TryGetModelColor(out _) ? null : appearance?.FaceMaterials;
            if (materialIds != null && materialIds.Length != faces)
                throw new InvalidDataException(item.name + "의 부위별 색 정보와 메시가 다릅니다.");
            for (int face = 0; face < faces; face++) faceSlots.Add(remap[materialIds == null ? 0 : materialIds[face]]);
            instances.Add(new PhoneLayoutItem {
                name = item.name, x = item.x, z = item.z, yaw = Mathf.Repeat(item.yaw, 360),
                width = item.w, depth = item.d, firstTriangle = first, triangleCount = triangles.Count / 3 - first
            });
            count++;
        }
        if (count == 0)
            throw new InvalidDataException("방에 가구를 추가한 뒤 배치 전체를 확인해 주세요.");

        var bounds = new Bounds(vertices[0], Vector3.zero);
        foreach (var vertex in vertices) bounds.Encapsulate(vertex);
        var size = bounds.size;
        if (!(size.x >= .001f && size.x <= 100f && size.y >= .001f && size.y <= 100f && size.z >= .001f && size.z <= 100f))
            throw new InvalidDataException("배치의 폭·깊이·높이가 휴대폰 AR의 지원 범위(1mm~100m)를 벗어났습니다.");
        var pivot = new Vector3(bounds.center.x, bounds.min.y, bounds.center.z);
        PhoneSubmission payload = new PhoneSubmission();
        if (count > 1 && count <= 512) {
            var floor = PhoneLayoutFloor(pivot);
            if (floor != null) {
                foreach (var item in instances) { item.x -= pivot.x; item.z -= pivot.z; }
                payload = new PhoneLayoutRequest { layout = new PhoneLayout { items = instances.ToArray(), floor = floor } };
            }
        }
        payload.appearance = new PhoneColors { palette = palette.ToArray(),
            faceMaterials = palette.Count == 1 ? "" : Convert.ToBase64String(faceSlots.ToArray()) };
        payload.name = $"가구 배치 · {count}개";
        payload.modelCredit = string.Join(" | ", credits);
        payload.widthMm = Mathf.RoundToInt(size.x * 1000);
        payload.depthMm = Mathf.RoundToInt(size.z * 1000);
        payload.heightMm = Mathf.RoundToInt(size.y * 1000);
        payload.meshBase64 = Convert.ToBase64String(EncodePhoneMesh(vertices, triangles, pivot));
        return payload;
    }

    PhoneFloor PhoneLayoutFloor(Vector3 pivot)
    {
        // The local phone gets only the usable floor outline or occupied floor strips.
        // No image, architecture, opening, room label or project identifier is included.
        if (HasAnalyzedPlan) {
            var rects = FloorplanGeometry.DisjointFloorRects(data.floorplan, 16384);
            if (rects == null || rects.Count == 0) return null;
            float scale = PlanScale;
            return new PhoneFloor { rects = rects.ConvertAll(r => new PhoneRect {
                x = r.x * scale - pivot.x, z = r.z * scale - pivot.z,
                width = r.w * scale, depth = r.d * scale
            }).ToArray() };
        }
        var outline = ManualARBoundary() ?? new[] { Vector2.zero, new Vector2(data.w, 0), new Vector2(data.w, data.d), new Vector2(0, data.d) };
        if (outline.Length > 256) return null;
        return new PhoneFloor { outline = Array.ConvertAll(outline, p => new PhonePoint { x = p.x - pivot.x, z = p.y - pivot.z }) };
    }

    static void AppendOriginalPhoneMesh(CatalogItem product, Transform part, Transform frame, List<Vector3> vertices, List<int> triangles)
    {
        var source = VisualMeshBinary.Read(FurnitureVisualMeshes.ReadSource(product));
        if (source.VertexCount > 500000 - vertices.Count || source.Indices.Length > 3000000 - triangles.Count)
            throw new InvalidDataException("휴대폰 AR로 보낼 모델이 너무 큽니다.");
        var coords = source.Coordinates;
        Vector3 Point(int i) => new Vector3(coords[i*3], coords[i*3+1], coords[i*3+2]);
        var bounds = new Bounds(Point(0), Vector3.zero);
        for (int i = 1; i < source.VertexCount; i++) bounds.Encapsulate(Point(i));
        var pivot = new Vector3(bounds.center.x, bounds.min.y, bounds.center.z);
        var relative = frame.worldToLocalMatrix * part.localToWorldMatrix;
        int first = vertices.Count;
        for (int i = 0; i < source.VertexCount; i++) vertices.Add(relative.MultiplyPoint3x4(Point(i) - pivot));
        foreach (int i in source.Indices) triangles.Add(first + i);
    }

    static void AppendPhoneModel(Transform model, Transform frame, List<Vector3> vertices, List<int> triangles)
    {
        int start = triangles.Count;
        foreach (var part in model.GetComponentsInChildren<MeshFilter>(true)) {
            var mesh = part.sharedMesh;
            if (mesh == null || !mesh.isReadable)
                throw new InvalidDataException(model.name + "의 메시를 읽지 못했습니다.");
            var indices = mesh.triangles;
            // Match the vertex and triangle limits accepted by the phone relay's RMV1 reader.
            if (mesh.vertexCount > 500000 - vertices.Count || indices.Length > 3000000 - triangles.Count)
                throw new InvalidDataException("휴대폰 AR로 보낼 모델이 너무 큽니다. 가구 수를 줄이거나 한 개를 선택해 주세요.");
            int first = vertices.Count;
            var relative = frame.worldToLocalMatrix * part.transform.localToWorldMatrix;
            foreach (var v in mesh.vertices) vertices.Add(relative.MultiplyPoint3x4(v));
            foreach (int i in indices) triangles.Add(first + i);
        }
        if (triangles.Count == start) throw new InvalidDataException(model.name + "에 표시할 가구 메시가 없습니다.");
    }

    static byte[] EncodePhoneMesh(List<Vector3> vertices, List<int> triangles, Vector3 pivot)
    {
        using var buffer = new MemoryStream();
        using var writer = new BinaryWriter(buffer);
        writer.Write(0x31564d52); writer.Write(vertices.Count); writer.Write(triangles.Count / 3);
        foreach (var vertex in vertices) {
            var v = vertex - pivot;
            writer.Write(v.x); writer.Write(v.y); writer.Write(v.z);
        }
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
