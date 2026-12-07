using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.UIElements;

// Runs the real application in Editor Play mode. No scene, prefab, or user save is overwritten.
[InitializeOnLoad]
public static partial class LightweightMeshPlayCheck
{
    const string Key = "RoomAR.MeshPlayCheck.";
    const BindingFlags Fields = BindingFlags.Instance | BindingFlags.NonPublic;
    static readonly Stack<IEnumerator> steps = new();
    static readonly List<string> passes = new(), errors = new();
    static readonly List<string> ownSaves = new();
    static RoomPrototype app;
    static double deadline;
    static double enterAfter;
    static string output;
    static EditorWindow gameView;
    static VisualElement inputRoot;
    static EventBase scriptedPointerEvent;
    [Serializable] class Result {
        public string status, unityVersion, utc, evidence, error;
        public string[] assertions, runtimeErrors;
    }

    static LightweightMeshPlayCheck()
    {
        EditorApplication.playModeStateChanged += StateChanged;
        EditorApplication.update += CheckRequestedRerun;
    }

    // Only the explicitly launched check session listens for a local rerun request.
    // Normal project opens do not run tests or touch user scenes automatically.
    static void CheckRequestedRerun()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling || EditorApplication.isUpdating) return;
        var args = Environment.GetCommandLineArgs();
        int i = Array.IndexOf(args, "--mesh-check-output");
        if (i < 0 || i + 1 >= args.Length) return;
        var request = Path.Combine(args[i + 1], "rerun.request");
        if (!File.Exists(request)) return;
        File.Delete(request);
        Run();
    }

    [MenuItem("Room AR/Run lightweight mesh Play checks")]
    public static void Run()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
            throw new InvalidOperationException("Stop Play mode before starting this check.");
        var args = Environment.GetCommandLineArgs();
        int i = Array.IndexOf(args, "--mesh-check-output");
        output = i >= 0 && i + 1 < args.Length ? args[i + 1]
            : EditorUtility.SaveFolderPanel("Save Play mode test evidence", "", "");
        if (string.IsNullOrEmpty(output)) return;
        // Do not silently discard a developer's unsaved scene when invoked from the menu.
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        Directory.CreateDirectory(output);
        File.WriteAllText(Path.Combine(output, "result.json"), "{\"status\":\"starting\"}");
        SessionState.SetString(Key + "output", output);
        SessionState.SetBool(Key + "active", true);
        SessionState.SetBool(Key + "quit", args.Contains("--mesh-check-quit"));
        EditorSceneManager.OpenScene("Assets/Prototype.unity");
        UIAssets.Prepare();
        AppBranding.Configure();
        ConfigurePortraitView();
        // Let the Editor's deferred startup tasks create UserSettings/Search.index first.
        // Starting Play immediately from -executeMethod prevents that initialization.
        enterAfter = EditorApplication.timeSinceStartup + 3;
        EditorApplication.update -= EnterWhenReady;
        EditorApplication.update += EnterWhenReady;
    }

    static void EnterWhenReady() {
        if (EditorApplication.timeSinceStartup < enterAfter || EditorApplication.isCompiling || EditorApplication.isUpdating) return;
        EditorApplication.update -= EnterWhenReady;
        EditorApplication.isPlaying = true;
    }

    [MenuItem("Room AR/Set portrait Game view")]
    public static void ConfigurePortraitView() => ConfigureGameView("Room AR phone", 720, 1560);

    static void ConfigureGameView(string title, int width, int height)
    {
        // Editor-only reflection: Unity exposes no public API for adding Game view sizes.
        // This affects the local preview size, never the player's UI or project settings.
        var editor = typeof(EditorWindow).Assembly;
        var sizesType = editor.GetType("UnityEditor.GameViewSizes");
        var sizes = typeof(ScriptableSingleton<>).MakeGenericType(sizesType).GetProperty("instance").GetValue(null);
        var group = sizesType.GetProperty("currentGroup").GetValue(sizes);
        var type = group.GetType();
        var texts = (string[])type.GetMethod("GetDisplayTexts").Invoke(group, null);
        int index = Array.FindIndex(texts, s => s.StartsWith(title, StringComparison.Ordinal));
        if (index < 0) {
            var sizeType = editor.GetType("UnityEditor.GameViewSizeType");
            var size = Activator.CreateInstance(editor.GetType("UnityEditor.GameViewSize"),
                Enum.Parse(sizeType, "FixedResolution"), width, height, title);
            type.GetMethod("AddCustomSize").Invoke(group, new[] { size });
            index = (int)type.GetMethod("GetTotalCount").Invoke(group, null) - 1;
        }
        gameView = EditorWindow.GetWindow(editor.GetType("UnityEditor.GameView"));
        gameView.GetType().GetProperty("selectedSizeIndex").SetValue(gameView, index);
        gameView.Show(); gameView.Repaint();
    }

    static void StateChanged(PlayModeStateChange state)
    {
        if (!SessionState.GetBool(Key + "active", false)) return;
        if (state == PlayModeStateChange.EnteredPlayMode) {
            output = SessionState.GetString(Key + "output", "");
            passes.Clear(); errors.Clear(); ownSaves.Clear(); steps.Clear();
            File.WriteAllText(Path.Combine(output, "progress.log"), "");
            Application.runInBackground = true;
            Application.logMessageReceived += OnLog;
            gameView = EditorWindow.GetWindow(typeof(EditorWindow).Assembly.GetType("UnityEditor.GameView"));
            gameView.Show();
            deadline = EditorApplication.timeSinceStartup + 480;
            File.WriteAllText(Path.Combine(output, "result.json"), "{\"status\":\"running_in_unity_play_mode\"}");
            steps.Push(CheckApp());
            EditorApplication.update += Tick;
        } else if (state == PlayModeStateChange.EnteredEditMode) {
            bool quit = SessionState.GetBool(Key + "quit", false);
            int exit = SessionState.GetInt(Key + "exit", 1);
            SessionState.SetBool(Key + "active", false);
            if (quit) EditorApplication.Exit(exit);
        }
    }

    static void OnLog(string text, string stack, LogType type) {
        if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert)
            errors.Add(text + "\n" + stack);
    }
    static void Tick()
    {
        try {
            gameView?.Repaint();
            if (EditorApplication.timeSinceStartup > deadline) throw new TimeoutException("Play check exceeded 480 seconds");
            if (steps.Count == 0) { Finish(null); return; }
            var next = steps.Peek();
            if (!next.MoveNext()) { steps.Pop(); return; }
            if (next.Current is IEnumerator nested) steps.Push(nested);
        } catch (Exception e) { Finish(e); }
    }
    static IEnumerator Wait(float seconds = .2f) {
        double end = EditorApplication.timeSinceStartup + seconds;
        while (EditorApplication.timeSinceStartup < end) yield return null;
    }
    static T Get<T>(string field) => (T)typeof(RoomPrototype).GetField(field, Fields).GetValue(app);
    static CatalogItem[] Products => JsonUtility.FromJson<CatalogList>(Resources.Load<TextAsset>("FurnitureCatalog").text).products;
    static CatalogItem Product(string id) => Products.Single(p => p.id == id);
    static RoomData Data => Get<RoomData>("data");
    static VisualElement Root => app.GetComponent<UIDocument>().rootVisualElement;
    static void Require(bool ok, string description) {
        if (!ok) throw new Exception(description);
        passes.Add(description);
        Debug.Log("MESH PLAY PASS: " + description);
        File.AppendAllText(Path.Combine(output, "progress.log"), description + "\n");
    }
    static Button Button(string text) {
        var buttons = Root.Query<Button>().ToList();
        var button = buttons.SingleOrDefault(b => b.text == text);
        if (button == null) throw new Exception("Missing UI button: " + text + "; screen=" + Get<int>("screen") +
            "; available=" + string.Join(" | ", buttons.Select(b => b.text)) +
            "; attached=" + (Root.panel != null) + "; rootMatches=" + ReferenceEquals(Root, Get<VisualElement>("root")));
        return button;
    }
    static void Press(Button button) {
        button.GetFirstAncestorOfType<ScrollView>()?.ScrollTo(button);
        button.Focus();
        using var e = NavigationSubmitEvent.GetPooled();
        e.target = button;
        button.SendEvent(e);
    }
    static void Press(string text) => Press(Button(text));
    static Button Row(string title) => Root.Query<Button>().ToList().Single(b =>
        b.Query<Label>(className: "row-title").ToList().Any(l => l.text == title));
    static Button PlacedFurnitureCard(FurnitureData item) {
        return Root.Q<Button>("placed-" + item.id, "placed-choice") ??
            throw new Exception("Missing placement card for furniture instance " + item.id);
    }
    static void FurnitureDetails(bool open) {
        int current = Get<int>("screen");
        if (open && current == 4) {
            var selectedItem = Data.furniture[Get<int>("selected")];
            Press("배치 검토");
            Require(Get<int>("screen") == 5, "The placement editor opens layout review");
            Press("가구 정보 수정");
            Require(Data.furniture[Get<int>("selected")].id == selectedItem.id,
                "Review opens the details of the selected furniture instance");
        } else if (!open && current == 18) Press("배치로 돌아가기");
        Require(Get<int>("screen") == (open ? 18 : 4), open ? "Open the selected furniture's details" : "Return directly to placement controls");
    }
    static void CheckRegisteredFurniturePreviews()
    {
        var atlas = Get<object>("catalogPreviews");
        var find = atlas.GetType().GetMethod("FindPlaced");
        Sprite PreviewFor(CatalogItem p) => (Sprite)find.Invoke(atlas, new object[] { p.Place(), p });
        var chair = Product("CHAIR-003");
        var alias = new CatalogItem { id = "preview-registry-test", visualMesh = "registry", type = "의자", name = "검사용 의자",
            widthMm = chair.widthMm, depthMm = chair.depthMm, heightMm = chair.PlacementHeightMm, visualMeshSha256 = chair.visualMeshSha256 };
        var expected = PreviewFor(chair);
        Require(expected != null && PreviewFor(alias) == expected, "Registry alias with the same mesh and physical dimensions reuses the catalog sprite");
        Require(PreviewFor(new CatalogItem { id = "preview-basic-test" }) == null, "Basic furniture requests a shape card");

        // This upright pyramid has a narrow tip and a broad base, so upside-down
        // readback on a graphics backend is visible even in a tiny thumbnail.
        byte[] bytes;
        using (var memory = new MemoryStream()) {
            using (var writer = new BinaryWriter(memory, System.Text.Encoding.UTF8, true)) {
                writer.Write(0x31564D52); writer.Write(5); writer.Write(6);
                foreach (var v in new float[] {-1,0,-1, 1,0,-1, 1,0,1, -1,0,1, 0,1,0}) writer.Write(v);
                foreach (var i in new[] {0,3,2, 0,2,1, 0,1,4, 1,2,4, 2,3,4, 3,0,4}) writer.Write(i);
            }
            bytes = memory.ToArray();
        }
        using var sha = System.Security.Cryptography.SHA256.Create();
        alias.visualMeshSha256 = BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
        alias.widthMm = alias.depthMm = 500; alias.heightMm = 1100;
        string path = Path.Combine(Application.persistentDataPath, "registry-meshes", alias.visualMeshSha256 + ".rmv");
        bool existed = File.Exists(path);
        try {
            if (!existed) RegistryMeshCache.Store(Application.persistentDataPath, alias.visualMeshSha256, bytes);
            var sprite = PreviewFor(alias);
            Require(sprite != null && sprite.texture != expected.texture && PreviewFor(alias) == sprite,
                "A genuinely independent registry mesh renders its own reusable thumbnail");
            var tex = sprite.texture;
            var target = RenderTexture.GetTemporary(tex.width, tex.height, 0, RenderTextureFormat.ARGB32);
            var previous = RenderTexture.active;
            var readable = new Texture2D(tex.width, tex.height, TextureFormat.RGBA32, false);
            try {
                Graphics.Blit(tex, target);
                RenderTexture.active = target;
                readable.ReadPixels(new Rect(0, 0, tex.width, tex.height), 0, 0);
                var pixels = readable.GetPixels32();
                int bottom = 0, top = 0;
                for (int i = 0; i < pixels.Length; i++) {
                    if (pixels[i].a < 128) continue;
                    if (i / tex.width < tex.height / 2) bottom++; else top++;
                }
                Require(top > 50 && bottom > top && top + bottom < pixels.Length * .8f,
                    $"Rendered furniture silhouette is visible and upright on a transparent background (bottom={bottom}, top={top})");
            } finally {
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(target);
                UnityEngine.Object.Destroy(readable);
            }
        } finally {
            if (!existed && File.Exists(path)) File.Delete(path);
        }
    }
    static void OpenEditorAfterCatalogChoice() {
        Require(Get<int>("screen") == 3, "Selecting a catalog card keeps the gallery open");
        Press("배치 편집으로");
        Require(Get<int>("screen") == 4, "The catalog footer opens the placement editor");
    }
    static void Number(string label, float value) {
        var field = Root.Query<FloatField>().ToList().Single(f =>
            f.parent.Q<Label>(className: "field-label")?.text == label);
        field.value = value; // Sends the real ChangeEvent used by user-entered values.
    }
    static void Pose(float x, float z, float yaw) {
        bool fromPlacement = Get<int>("screen") == 4;
        FurnitureDetails(true);
        Number("가로 X (m)", x); Number("세로 Z (m)", z); Number("회전 (°)", yaw);
        if (fromPlacement) FurnitureDetails(false);
    }
    static void CheckPlaced(CatalogItem product, int count, string route)
    {
        Require(Get<int>("screen") == 4 && Data.furniture.Count == count, route + " opens placement: " + product.id);
        var f = Data.furniture[count - 1];
        Require(f.catalogId == product.id, route + " exact product identity: " + product.id);
        var model = Get<List<GameObject>>("models").Last();
        var filters = model.GetComponentsInChildren<MeshFilter>();
        Require(filters.Length == 1 && filters[0].name == "Visual mesh", route + " uses lightweight mesh, not primitives: " + product.id);
        var mesh = filters[0].sharedMesh;
        int minimumTriangles = string.IsNullOrEmpty(product.modelCredit) ? 10000 : 1;
        Require(mesh != null && mesh.triangles.Length / 3 >= minimumTriangles && mesh.triangles.Length / 3 <= 40000,
            route + " triangle count: " + product.id);
        var size = Vector3.Scale(mesh.bounds.size, filters[0].transform.localScale);
        Require(Vector3.Distance(size, new Vector3(f.w, f.h, f.d)) < .0001f,
            route + " metre dimensions: " + product.id);
        Require(Mathf.Abs(mesh.bounds.min.y) < .0001f, route + " floor pivot: " + product.id);
        Require(model.GetComponentsInChildren<Collider>().Length == 0 && model.GetComponentsInChildren<Rigidbody>().Length == 0,
            route + " has no collision component: " + product.id);
    }

    static IEnumerator CheckApp()
    {
        yield return Wait(2);
        app = UnityEngine.Object.FindFirstObjectByType<RoomPrototype>();
        Require(app != null && app.GetComponent<UIDocument>() != null, "Real RoomPrototype and UIDocument started");
        SetPointerIsolation(Root);
        Require(Root.panel != null && Root.Query<Button>().ToList().Count > 0, "Runtime UI is attached and contains buttons");
        Require(Get<UnityEngine.InputSystem.InputAction>("backAction")?.enabled == true,
            "Integrated Back input action is enabled");
        Require(!PlayerSettings.SplashScreen.showUnityLogo && PlayerSettings.SplashScreen.logos.Length == 1 &&
            AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Branding/AppIcon.png") != null,
            "Teammate branding assets and single-logo startup settings are retained");
        Require(Get<int>("screen") == 0 && Button("구매자") != null && Button("판매자") != null,
            "Launch offers buyer and seller before entering a project");
        if (Environment.GetCommandLineArgs().Contains("--plan-scale-check")) {
            yield return CheckPlanMeasurement();
            Require(errors.Count == 0, "No runtime errors while calibrating the plan");
            yield break;
        }
        yield return Shot("00-role-choice");
        Press("판매자"); yield return Wait();
        Require(Get<int>("screen") == 17 && Button("판매자 등록 화면 열기") != null,
            "Seller role leads to registration with a configured server or local Mac registry");
#if UNITY_EDITOR_OSX
        if (Environment.GetCommandLineArgs().Contains("--phone-ar-check")) yield return CheckLocalSellerRegistration();
#endif
        Press("역할 선택"); yield return Wait();
        Press("구매자"); yield return Wait();
        Require(Get<int>("screen") == 1 && Button("새 프로젝트") != null, "Buyer role reaches saved rooms");
        if (Environment.GetCommandLineArgs().Contains("--catalog-gallery-check")) {
            yield return CheckFurnitureSelectionAppearance();
            yield return CheckSampleRoomForGallery();
            yield return CheckCatalogGallery();
            Require(errors.Count == 0, "No runtime errors in the furniture gallery");
            yield break;
        }
        if (Environment.GetCommandLineArgs().Contains("--sample-room-check")) {
            yield return CheckSampleRoomForGallery();
            Require(errors.Count == 0, "No runtime errors in the buyer sample room");
            yield break;
        }
        if (Environment.GetCommandLineArgs().Contains("--ar-item-drag-check")) {
            yield return StartCatalogTestRoom(false, "AR 개별 가구 이동", 6, 5);
            yield return ChooseCatalogFurniture(Product("CHAIR-001"));
            Pose(1, 1, 15);
            yield return ChooseCatalogFurniture(Product("DESK-001"));
            Pose(2.2f, 1, 0);
            yield return CheckARRehearsal();
            Require(errors.Count == 0, "No runtime errors during AR furniture editing");
            yield break;
        }
        if (Environment.GetCommandLineArgs().Contains("--furniture-overlap-check")) {
            yield return CheckBlockedFurnitureEdits();
            Require(errors.Count == 0, "No runtime errors during overlap editing");
            yield break;
        }
        if (Environment.GetCommandLineArgs().Contains("--other-furniture-check")) {
            yield return CheckNonChairCatalog();
            Require(errors.Count == 0, "No runtime errors during the desk, bed and wardrobe checks");
            yield break;
        }
        if (Environment.GetCommandLineArgs().Contains("--mixed-chair-check")) {
            yield return CheckMixedChairProjects();
            Require(errors.Count == 0, "No runtime errors during the distinct-chair catalog check");
            yield break;
        }
        VisualMeshValidation.Run();
        FloorplanValidation.Run();
        CheckManualShapes();
        Require(true,"Floorplan mesh volume, winding, holes, scale and malformed-input checks pass");
        Require(true, "All catalog meshes validated by Unity Mesh API");
        Press("새 프로젝트"); yield return Wait();
        Require(Get<int>("screen") == 10, "New project opens choice of plan or manual input");
        Require(Button("도면이 있어요") != null && Button("도면 없이 직접 만들기") != null, "Both room input routes are available");
        yield return Shot("10-room-input-choice");
        Press("도면 없이 직접 만들기"); yield return Wait();
        Require(Get<int>("screen") == 14, "Manual room starts with the shape picker");
        string testName = "경량 메시 실행 점검 " + DateTime.Now.ToString("HHmmss");
        Root.Query<TextField>().First().value = testName;
        ownSaves.Add(Path.Combine(Application.persistentDataPath, Data.projectId + ".json"));
        yield return CheckRoomInputAndBack();
        Press("추가"); yield return Wait();
        Press("제품 목록"); yield return Wait();
        Require(Root.Q(className: "product-choice") != null && Root.Q("product-link-input") == null,
            "Catalog tab contains product choices without a link form");
        Press("기본 형상도 보기"); yield return Wait();
        var basicChair = Products.First(p => p.type == "의자" && !p.HasVisualMesh);
        Require(Row(basicChair.name) != null, "Catalog filter includes products that use a basic shape");
        Press("3D 모델만 보기"); yield return Wait();
        Press("기본 가구"); yield return Wait();
        Require(Row("의자") != null && Root.Q(className: "product-choice") == null, "Basic furniture tab shows manual shapes");
        Press("상품 링크"); yield return Wait();
        Require(Root.Q("product-link-input") != null && Root.Q(className: "product-choice") == null,
            "Link tab shows lookup without catalog rows");
        Press("제품 목록"); yield return Wait();
        yield return Shot("01-catalog");

        string[] ids = { "CHAIR-001", "DESK-001", "BED-003", "WARDROBE-001" };
        var poses = new[] { new Vector3(1, 1, 15), new Vector3(2.2f, 1, 0), new Vector3(1.4f, 3.4f, 0), new Vector3(4, 3.4f, 0) };
        for (int i = 0; i < ids.Length; i++) {
            if (i > 0) { Press("추가"); yield return Wait(); }
            var p = Product(ids[i]);
            var category = Root.Query<Button>().ToList().Single(b => b.text == p.type || b.text == "✓ " + p.type);
            Press(category); yield return Wait();
            Press(Row(p.name)); yield return Wait();
            OpenEditorAfterCatalogChoice(); yield return Wait();
            CheckPlaced(p, i + 1, "catalog button");
            Pose(poses[i].x, poses[i].y, poses[i].z); yield return Wait();
            var model = Get<List<GameObject>>("models")[i];
            Require(Vector3.Distance(model.transform.position, new Vector3(poses[i].x, 0, poses[i].y)) < .0001f &&
                Quaternion.Angle(model.transform.rotation, Quaternion.Euler(0, poses[i].z, 0)) < .001f,
                "Position and rotation inputs move actual mesh: " + p.id);
        }
        yield return CheckFurnitureBoundaryFeedback();
        yield return CheckPreviewGestures();
        // Restore the four comparison placements through the normal numeric UI.
        for (int i = 0; i < ids.Length; i++) {
            Press(PlacedFurnitureCard(Data.furniture.Single(f => f.catalogId == ids[i])));
            yield return Wait(); Pose(poses[i].x, poses[i].y, poses[i].z);
        }
        FurnitureDetails(false); yield return Wait();
        yield return Shot("02-four-furniture-3d");
        string beforeView = JsonUtility.ToJson(Data);
        Press("평면"); yield return Wait(); yield return Shot("03-floor-plan");
        Press("3D"); yield return Wait();
        Require(JsonUtility.ToJson(Data) == beforeView, "2D/3D switching preserves geometry and placement data");

        FurnitureDetails(true);
        Press("크기"); yield return Wait();
        float originalWidth = Data.furniture[3].w;
        Number("너비 (m)", originalWidth * 1.2f); yield return Wait();
        Require(Mathf.Abs(Data.furniture[3].w - originalWidth * 1.2f) < .0001f, "Size input changes selected furniture");
        FurnitureDetails(false); yield return Wait();
        CheckPlaced(Product(ids[3]), 4, "resize");
        FurnitureDetails(true); Press("크기"); yield return Wait();
        Press("상품 기본 크기로 복원"); yield return Wait();
        Require(Mathf.Abs(Data.furniture[3].w - originalWidth) < .0001f, "Product size restore works");
        Press("위치 · 회전"); yield return Wait();
        FurnitureDetails(false);
        Press("기기에 저장"); yield return Wait();
        Require(File.Exists(ownSaves[0]) && !Get<bool>("dirty"), "Save button writes project successfully");
        string savedJson = JsonUtility.ToJson(Data);
        Press("목록"); yield return Wait(); Press(Row(testName)); yield return Wait();
        Require(JsonUtility.ToJson(Data) == savedJson, "Saved project row reloads product IDs, sizes, and transforms");
        Require(Get<List<GameObject>>("models").All(m => m.GetComponentsInChildren<MeshFilter>().Length == 1 &&
            m.GetComponentInChildren<MeshFilter>().name == "Visual mesh"), "All four saved meshes reappear after reload");
        yield return Shot("04-reloaded");
        yield return CheckEditorBack();
        yield return CheckARRehearsal();

        // Hide only these temporary test placements before comparing individual URL models.
        // The saved four-product project was already checked; these changes are never saved.
        foreach (var id in ids) {
            Press(PlacedFurnitureCard(Data.furniture.Single(f => f.catalogId == id)));
            yield return Wait(); FurnitureDetails(true); Press("가상 제거"); yield return Wait();
            FurnitureDetails(false); yield return Wait();
        }

        Press("추가"); yield return Wait();
        Press("상품 링크"); yield return Wait();
        foreach (var invalid in new[] { "", "javascript:alert(1)", "https://www.ikea.com/kr/ko/p/unknown-item-00000000/",
            "https://www.ikea.com.evil.example/kr/ko/p/sandsberg-chair-black-80605430/",
            Product("DESK-001").source + "?variant=untested", Product("DESK-001").source.Replace("/kr/", "/se/") }) {
            Root.Q<TextField>("product-link-input").value = invalid;
            Press("링크로 가구 찾기"); yield return Wait();
            Require(Get<int>("screen") == 3 && Data.furniture.Count == 4 && Root.Query<Label>(className: "note").ToList().Any(),
                "Invalid/unregistered link does not place furniture: " + invalid);
        }
        var plain = Products.First(p => !p.HasVisualMesh && !string.IsNullOrEmpty(p.source));
        Root.Q<TextField>("product-link-input").value = plain.source;
        Press("링크로 가구 찾기"); yield return Wait();
        Require(Get<int>("screen") == 3 && Data.furniture.Count == 4 && Button("이 상품을 제원 기반 기본 형상으로 배치") != null,
            "Registered product without mesh requires explicit basic-shape choice");
        yield return Shot("05-link-without-model");
        Root.Q<TextField>("product-link-input").value = "https://example.invalid/changed";
        yield return Wait();
        Require(!Root.Query<Button>().ToList().Any(b => b.text == "이 상품을 제원 기반 기본 형상으로 배치"), "Changing link clears stale product action");

        int count = 4;
        foreach (var p in Products.Where(p => p.HasVisualMesh && !string.IsNullOrEmpty(p.source))) {
            Root.Q<TextField>("product-link-input").value = p.source + "?utm_source=play-check#details";
            Press("링크로 가구 찾기"); yield return Wait();
            CheckPlaced(p, ++count, "product link");
            if (p.id == "DESK-002") yield return Shot("06-link-desk");
            FurnitureDetails(true); Press("가상 제거"); yield return Wait();
            FurnitureDetails(false); yield return Wait();
            Press("추가"); yield return Wait();
        }
        Require(Get<Transform>("world").GetComponentsInChildren<Collider>(true).Length == 0,
            "No collision components remain in room after all placements");
        yield return CheckBasicFurnitureBoundary();
        // Start a fresh project so earlier removed, renamed or rotated test furniture
        // cannot influence this reproduction or be written to its save.
        Press("목록"); yield return Wait();
        Press("저장하지 않고 계속"); yield return Wait();
        Press("새 프로젝트"); yield return Wait();
        Press("도면 없이 직접 만들기"); yield return Wait();
        ownSaves.Add(Path.Combine(Application.persistentDataPath, Data.projectId + ".json"));
        Root.Query<TextField>().First().value = "같은 의자 4개 " + Data.projectId;
        PressManual("manual-shape-l"); yield return Wait();
        PressManual("manual-shape-next"); yield return Wait();
        ManualCm("manual-room-width", 600); ManualCm("manual-room-depth", 500);
        PressManual("manual-size-next"); yield return Wait();
        PressManual("manual-finish"); yield return Wait();
        Require(Data.furniture.Count == 0 && Data.roomInput == "manual", "Four-chair regression starts with an empty L-shaped room");
        yield return CheckFourChairs(4);
        yield return Shot("24-four-identical-chairs");
        Press("기기에 저장"); yield return Wait();
        string fourChairSave = JsonUtility.ToJson(Data);
        Press("목록"); yield return Wait(); Press(Row(Data.name)); yield return Wait();
        Require(JsonUtility.ToJson(Data) == fourChairSave, "Four identical chairs keep their individual IDs and positions after reopening");
        CheckVisibleChairs();
        yield return CheckMixedChairProjects();
        yield return CheckBlockedFurnitureEdits();
        yield return CheckSampleRoomForGallery();
        foreach (var type in new[] { "의자", "책상", "침대", "옷장" })
            Require(Products.Count(p => p.type == type && p.HasVisualMesh) >= 15, "At least fifteen distinct 3D furniture entries: " + type);
        Require(errors.Count == 0, "No runtime errors, exceptions, or failed assertions");
    }

    static IEnumerator CheckSampleRoomForGallery()
    {
        if (Get<int>("screen") != 1) {
            Press("목록"); yield return Wait();
            if (Get<int>("screen") == 12) { Press("저장하지 않고 계속"); yield return Wait(); }
        }
        Press("샘플 방 체험"); yield return Wait();
        var room = Data;
        var items = room.furniture;
        Require(Get<int>("screen") == 4 && room.w == 4f && room.d == 3f &&
            items.Select(f => f.catalogId).SequenceEqual(new[] { "DESK-001", "CHAIR-003", "CHAIR-003" }) &&
            items.Select(f => f.id).Distinct().Count() == 3, "Buyer sample opens a measured desk and two distinct BERGMUND instances");
        var desk = items[0];
        Require(desk.x == 2f && desk.z == 1.5f && items.All(f => f.x == desk.x) &&
            items[1].z == desk.z - 1f && items[2].z == desk.z + 1f &&
            items[1].yaw == 180f && items[2].yaw == 0f,
            "Sample chair centres are two metres apart, face the desk, and sit one metre from its centre");
        Require(items.All(f => Invoke<bool>("FurnitureInsideRoom", f)) && !Invoke<bool>("HasFurnitureOverlap"),
            "Every sample footprint is inside the room and clear of the others");
        Require(Get<List<GameObject>>("models").Count == 3 && Get<List<GameObject>>("models").All(m =>
            m.GetComponentsInChildren<MeshFilter>().Single().name == "Visual mesh"), "All three sample furniture meshes render");

        string file = Path.Combine(Application.persistentDataPath, room.projectId + ".json");
        ownSaves.Add(file);
        Press("기기에 저장"); yield return Wait();
        string expectedProject = room.projectId;
        int expectedRevision = room.layoutRevision;
        var expectedOutline = ManualRoomGeometry.Points(room);
        // Snapshot the metric/identity fields. Unity can materialize previously null
        // inline serializable classes when it reads the same project from JSON.
        var expectedItems = items.Select(f => (f.id, f.catalogId, f.name, f.type, f.removed,
            size: new Vector3(f.w, f.h, f.d), point: new Vector2(f.x, f.z), f.yaw)).ToArray();
        void CheckSavedSample(string stage) {
            Require(Data.projectId == expectedProject && Data.name == room.name &&
                Data.roomInput == "manual" && Data.layoutRevision == expectedRevision &&
                Data.w == room.w && Data.d == room.d && Data.h == room.h &&
                ManualRoomGeometry.Points(Data).SequenceEqual(expectedOutline),
                stage + " preserves the sample project identity, revision and measured room boundary");
            Require(Data.furniture.Count == expectedItems.Length, stage + " preserves the sample furniture count");
            for (int i = 0; i < expectedItems.Length; i++) {
                var f = Data.furniture[i]; var e = expectedItems[i];
                Require(f.id == e.id && f.catalogId == e.catalogId && f.name == e.name && f.type == e.type &&
                    f.removed == e.removed && Vector3.Distance(new Vector3(f.w,f.h,f.d),e.size) < .0001f &&
                    Vector2.Distance(new Vector2(f.x,f.z),e.point) < .0001f && Mathf.Abs(Mathf.DeltaAngle(f.yaw,e.yaw)) < .001f,
                    stage + " preserves instance identity, orientation and metric dimensions for sample item " + i);
            }
        }
        Require(File.Exists(file) && !Get<bool>("dirty"), "Sample room saves through the placement editor");
        Press("목록"); yield return Wait();
        Press(Root.Q<Button>("saved-room-" + room.projectId)); yield return Wait();
        CheckSavedSample("Reopening");
        yield return Shot("sample-room-layout");
        Press("AR로 확인"); yield return Wait();
        Press("배치 전체 AR"); yield return Wait();
        Require(!Get<bool>("singleFurnitureAR") && Get<int>("screen") == 6, "Sample uses the normal whole-layout AR entry");
#if UNITY_EDITOR_OSX
        CheckPhoneLayoutGeometry();
        if (Environment.GetCommandLineArgs().Contains("--phone-ar-check")) yield return CheckPhoneQR("sample-room-layout-qr");
#endif
        Press("이전"); yield return Wait();
        Press("이전"); yield return Wait();
        Require(Get<int>("screen") == 4, "Returning from whole-layout AR opens the editable sample");
        CheckSavedSample("Returning from whole-layout AR");
    }

    static IEnumerator CheckFourChairs(int additions)
    {
        var chair = Product("CHAIR-001");
        for (int i = 0; i < additions; i++) {
            int previousCount = Data.furniture.Count;
            Press("추가"); yield return Wait();
            Press("제품 목록"); yield return Wait();
            Press(chair.type); yield return Wait();
            Press(Row(chair.name)); yield return Wait();
            OpenEditorAfterCatalogChoice(); yield return Wait();
            Require(Get<int>("screen") == 4 && Data.furniture.Count == previousCount + 1,
                $"Adding another {chair.id} through the catalog creates a new placement in the {Data.roomInput} room");
        }
        CheckVisibleChairs();
    }

    static IEnumerator CheckStackedChairRecovery()
    {
        var chairs = Data.furniture.Where(f => f.catalogId == "CHAIR-001").ToArray();
        Require(chairs.Length == 4, "Four chair instances have separate placement cards");
        for (int i = 0; i < chairs.Length; i++) {
            var expected = chairs[i].name + " " + (i + 1);
            Require(PlacedFurnitureCard(chairs[i]).Query<Label>().ToList().Any(l => l.text == expected),
                "Duplicate chair card shows its instance number " + (i + 1));
        }
        var first = chairs[0];
        var fourth = chairs[3];
        Press(PlacedFurnitureCard(first)); yield return Wait();
        Require(Data.furniture[Get<int>("selected")] == first, "Selecting the first chair card selects its instance");
        Press(PlacedFurnitureCard(fourth)); yield return Wait();
        Require(Data.furniture[Get<int>("selected")] == fourth, "Selecting the fourth chair card selects its instance");
        Press("기기에 저장"); yield return Wait();
        // Reproduce a layout from versions that allowed stacking, using only
        // the fixture's own temporary save. Current UI edits forbid this pose.
        string path = Path.Combine(Application.persistentDataPath, Data.projectId + ".json");
        var legacy = JsonUtility.FromJson<RoomData>(File.ReadAllText(path));
        var oldFourth = legacy.furniture.Single(f => f.id == fourth.id);
        oldFourth.x = first.x; oldFourth.z = first.z; oldFourth.yaw = first.yaw;
        File.WriteAllText(path, JsonUtility.ToJson(legacy, true));
        Press("목록"); yield return Wait(); Press(Row(Data.name)); yield return Wait();
        first = Data.furniture.Single(f => f.id == first.id);
        fourth = Data.furniture.Single(f => f.id == fourth.id);
        Require(first.x == fourth.x && first.z == fourth.z,
            "Previously stacked copies retain their saved positions on opening");
        string previousFile = File.ReadAllText(path);
        Require(!Invoke<bool>("Save") && File.ReadAllText(path) == previousFile,
            "A legacy overlap cannot overwrite the existing save");
        Press("AR로 확인"); yield return Wait();
        Press("배치 전체 AR"); yield return Wait();
        Require(Get<int>("screen") == 13, "An overlapping legacy layout must be repaired before whole-layout AR");
        Press("이전"); yield return Wait();
        var unchanged = Data.furniture.Where(f => f.id != fourth.id).Select(f => JsonUtility.ToJson(f)).ToArray();
        Press(PlacedFurnitureCard(fourth)); yield return Wait();
        FurnitureDetails(true); Press("위치 · 회전"); yield return Wait();
        Press("빈자리로 옮기기"); yield return Wait();
        FurnitureDetails(false); yield return Wait();
        Require(Data.furniture[Get<int>("selected")].id == fourth.id && (first.x != fourth.x || first.z != fourth.z) &&
            unchanged.SequenceEqual(Data.furniture.Where(f => f.id != fourth.id).Select(f => JsonUtility.ToJson(f))),
            "Moving one saved, stacked chair to free space leaves all other pieces exactly as saved");
        CheckVisibleChairs();
    }

    static void CheckVisibleChairs()
    {
        var chairs = Data.furniture.Where(f => !f.removed && f.catalogId == "CHAIR-001").ToList();
        Require(chairs.Count == 4 && chairs.Select(f => f.id).Distinct().Count() == 4,
            "The four catalog copies have separate instance IDs in the " + Data.roomInput + " room");
        var planRoom = Data.roomInput == "plan" ? Data.floorplan.rooms.Single(r => r.id == Data.selectedPlanRoom) : null;
        for (int i = 0; i < chairs.Count; i++) {
            var chair = chairs[i];
            Require(Invoke<bool>("FurnitureInsideRoom", chair), "Entire chair footprint fits the floor, copy " + (i + 1));
            if (planRoom != null) {
                float scale = Data.w / Data.floorplan.width;
                Require(FloorplanGeometry.Contains(planRoom.rectangles, chair.x / scale, chair.z / scale),
                    "New chair stays in the selected analyzed room, copy " + (i + 1));
            }
            // New catalog items have zero yaw; their specified width and depth give the exact rectangular footprint.
            for (int j = 0; j < i; j++) {
                var other = chairs[j];
                Require(Mathf.Abs(chair.x - other.x) >= (chair.w + other.w) * .5f - .001f ||
                    Mathf.Abs(chair.z - other.z) >= (chair.d + other.d) * .5f - .001f,
                    $"Chair footprints {j+1} and {i+1} are separate in the {Data.roomInput} room");
            }
            var model = Invoke<Transform>("ModelFor", chair);
            var renderer = model == null ? null : model.GetComponentInChildren<MeshRenderer>();
            Require(renderer != null && renderer.enabled && renderer.gameObject.activeInHierarchy,
                $"Chair {i+1} has its own active mesh renderer");
            // MeshPoint finds a point on an actual visible triangle in this camera view.
            int index = Data.furniture.IndexOf(chair);
            Require(Invoke<int>("PickFurniture", MeshPoint(index)) == index, $"Chair {i+1} is independently pickable in the 3D viewport");
        }
    }

    static IEnumerator CheckRoomInputAndBack()
    {
        string draft = JsonUtility.ToJson(Data);
        float originalWidth = Data.w;
        string id = Data.projectId;
        Press("이전"); yield return Wait();
        Require(Get<int>("screen") == 10 && JsonUtility.ToJson(Data) == draft, "Back from the shape picker keeps the draft and returns to input choice");
        Press("이전"); yield return Wait();
        Require(Get<int>("screen") == 1 && Get<bool>("dirty") && Button("작성 중인 프로젝트 계속") != null,
            "Back to home retains unsaved draft with resume action");
        Press("새 프로젝트"); yield return Wait();
        Require(Get<int>("screen") == 12 && Data.projectId == id, "Starting another project asks before discarding draft");
        Press("계속 편집"); yield return Wait();
        Require(Get<int>("screen") == 1 && JsonUtility.ToJson(Data) == draft, "Cancel new-project confirmation preserves draft");
        Press("작성 중인 프로젝트 계속"); yield return Wait();
        Require(Get<int>("screen") == 10 && Data.projectId == id, "Resume uses same draft instead of creating another project");
        yield return Escape();
        Require(Get<int>("screen") == 1 && Get<bool>("dirty"), "Escape returns to home with resumable draft intact; screen=" + Get<int>("screen") + "; focus=" + Application.isFocused);
        yield return Escape();
        Require(Get<int>("screen") == 12 && Data.projectId == id, "Home Escape asks before exiting with draft");
        yield return Escape();
        Require(Get<int>("screen") == 1 && JsonUtility.ToJson(Data) == draft, "Escape cancels exit without losing draft");
        Press("작성 중인 프로젝트 계속"); yield return Wait();
        Press("도면이 있어요"); yield return Wait();
        Require(Get<int>("screen") == 11 && !Button("도면 확인 · 방 크기 입력").enabledSelf,
            "Plan route opens image input and requires an image");
        Press("분석된 샘플 도면 사용"); yield return Wait();
        Require(Data.floorplan != null && Data.floorplan.rooms.Length > 0 && Data.floorplan.wall.Length > 0 &&
            !Get<bool>("planAnalyzing") && Button("도면 확인 · 방 크기 입력").enabledSelf && !Data.planScaleConfirmed,
            "Bundled original and matching analyzed sample are usable offline before scale confirmation");
        Press("도면 이미지 제거"); yield return Wait();
        Require(Data.floorplan == null && string.IsNullOrEmpty(Data.planImageBase64), "Removing bundled sample clears its image and geometry");
        string fixture = Path.Combine(output, "test-floorplan.png");
        File.Copy(Path.GetFullPath(Path.Combine(Application.dataPath,"../Tools/floorplan-ai/tests/floorplan-1506.png")),fixture,true);
        Require(Invoke<bool>("ImportPlanImage", fixture), "Actual PNG import starts real CubiCasa analysis");
        while(Get<bool>("planAnalyzing"))yield return Wait(.1f);
        yield return Wait();
        Require(Data.floorplan!=null && Data.floorplan.model=="CubiCasa5K / hg_furukawa_original", "Real CubiCasa output applied to uploaded image: "+Get<string>("planAnalysisState"));
        Require(Data.floorplan.checkpointSha256=="dd20b4e1bf1d670f2125107b079df06958b1ccd36e49a464ab739aeb00b8e7a2", "Previous experiment checkpoint is used");
        Require(Data.floorplan.device=="cpu" && Data.floorplan.pipelineVersion=="original-grid-wall-cleanup-v1", "CubiCasa stays on CPU with original-grid wall cleanup");
        Require(Data.floorplan.processedWidth==1024 && Data.floorplan.geometryWidth==1527 && Data.floorplan.geometryHeight==980 && Data.floorplan.width>1024,
            "Inference stays at 1024 while geometry is restored to the 1527x980 source grid");
        Require(Data.floorplan.cleanup!=null && Data.floorplan.cleanup.opening_kernel_size==5 && Data.floorplan.cleanup.contour_epsilon_pixels==3 && Data.floorplan.cleanup.minimum_component_area_pixels==400,
            "Wall cleanup uses the previous GPU experiment parameters at original resolution");
        Require(Data.floorplan.rooms.Length>1 && Data.floorplan.wall.Length>0, "Inference extracts multiple indoor regions and wall geometry");
        File.WriteAllText(Path.Combine(output,"floorplan-ai-result.json"),JsonUtility.ToJson(Data.floorplan,true));
        string encoded = Data.planImageBase64;
        Require(Data.roomInput == "plan" && encoded.Length > 0 && Root.Q<Image>("floorplan-image-preview")?.image != null,
            "Imported plan image appears in preview and project data");
        var analysis=Data.floorplan;
        Require(!Invoke<bool>("ImportPlanImage", Path.Combine(output, "missing.png")) && Data.planImageBase64 == encoded && Data.floorplan==analysis,
            "Failed plan import preserves previous valid image and AI geometry");
        yield return Shot("11-plan-image-input");
        Press("도면 확인 · 방 크기 입력"); yield return Wait();
        Require(Get<int>("screen") == 2 && Mathf.Approximately(Data.w, originalWidth) && Data.projectId == id,
            "Plan route preserves existing width and project identity");
        Require(!ScaleConfirmation.enabledSelf && !Button("가구 등록으로").enabledSelf,
            "An uploaded image needs an explicit measured length before it can be confirmed");
        Number("너비 (m)", 12); Number("높이 (m)",2.6f); yield return Wait();
        Root.Query<Toggle>().ToList().Single(t=>t.label=="입력한 너비를 실제 길이로 확인했습니다").value=true;
        Press("가구 등록으로"); yield return Wait();
        Require(Mathf.Abs(Data.d-12f*analysis.depth/analysis.width)<.0001f, "Calibrated floorplan uses one uniform scale on X and Z");
        Require(Root.Q(className: "product-choice") != null, "The first furniture screen opens on the catalog");
        Press("배치 편집으로"); yield return Wait();
        var planRoot=Get<Transform>("world").Find("AI floorplan");
        Require(planRoot!=null && planRoot.Find("AI walls")!=null && planRoot.childCount==analysis.rooms.Length+1,
            "AI output creates actual wall and separate indoor meshes");
        var wallFilter=planRoot.Find("AI walls").GetComponent<MeshFilter>();
        Require(wallFilter.sharedMesh.vertexCount>0 && Mathf.Abs(wallFilter.transform.localScale.y-Data.h)<.0001f,
            "Wall mesh has actual user-entered height");
        Require(Get<Transform>("world").Find("Reference floorplan image")==null, "Analyzed route replaces flat reference with reconstructed geometry");
        Require(Get<Transform>("world").GetComponentsInChildren<Collider>(true).Length==0, "Floorplan introduces no collision components");
        yield return Shot("12-ai-floorplan-walls");
        Press("평면");yield return Wait();yield return Shot("14-ai-floorplan-top");
        Press("3D");yield return Wait();
        var targetRoom=Data.floorplan.rooms[0];
        var otherRoom = Data.floorplan.rooms[1];
        Press(Root.Q<Button>("placement-room"));
        yield return Wait();
        Press(Root.Q<Button>("placement-room-" + otherRoom.id));
        yield return Wait();
        Require(Data.selectedPlanRoom == otherRoom.id, "Choosing another placement room applies its ID");
        Press(Root.Q<Button>("placement-room"));
        yield return Wait();
        Press(Root.Q<Button>("placement-room-" + targetRoom.id));
        yield return Wait();
        Press("추가"); yield return Wait();
        Press(Root.Query<Button>().ToList().Single(b=>b.text=="의자"||b.text=="✓ 의자"));yield return Wait();
        Press(Row(Product("CHAIR-001").name));yield return Wait();
        OpenEditorAfterCatalogChoice(); yield return Wait();
        CheckPlaced(Product("CHAIR-001"),1,"AI floorplan catalog");
        float scale=Data.w/analysis.width;
        Require(FloorplanGeometry.Contains(targetRoom.rectangles,Data.furniture[0].x/scale,Data.furniture[0].z/scale),
            "New furniture starts inside the selected predicted room");
        Require(PlacedFurnitureCard(Data.furniture[0]) != null && Button("배치 검토") != null &&
            !Root.Query<Button>().ToList().Any(b => b.text == "수치 조정" || b.text == "가구 정보 수정") && Root.Q<FloatField>() == null,
            "Placement editor shows the furniture card and review without precision controls");
        Press("추가");yield return Wait();
        Press("상품 링크"); yield return Wait();
        Root.Q<TextField>("product-link-input").value=Product("DESK-001").source;
        Press("링크로 가구 찾기");yield return Wait();
        CheckPlaced(Product("DESK-001"),2,"AI floorplan link");
        FurnitureDetails(true);
        Number("가로 X (m)",Data.furniture[1].x+1.5f);yield return Wait();
        FurnitureDetails(false);
        Require(Mathf.Abs(PlanWallHeight() - .25f) < .001f && Data.h == 2.6f,
            "Adding furniture defaults to cutaway walls without changing the room's stored height");
        Press("벽 전체 높이 보기"); yield return Wait();
        Require(Mathf.Abs(PlanWallHeight() - Data.h) < .001f, "Full-height control restores the measured plan wall geometry");
        Press("벽 낮게 보기"); yield return Wait();
        Require(Mathf.Abs(PlanWallHeight() - .25f) < .001f, "Cutaway control restores the low walls for furniture placement");
        yield return Shot("13-ai-floorplan-furniture");
        var originalFurniture=Data.furniture[0];
        var before=new Vector2(originalFurniture.x,originalFurniture.z);
        Vector2 point=MeshPoint(0);Pointer(EventType.MouseDown,point);Pointer(EventType.MouseDrag,point+new Vector2(10,5));Pointer(EventType.MouseUp,point+new Vector2(10,5));yield return Wait();
        Require(new Vector2(originalFurniture.x,originalFurniture.z)!=before, "Mouse dragging remains functional inside reconstructed floorplan");
        Press("기기에 저장"); yield return Wait();
        string saved = JsonUtility.ToJson(Data);
        Press("목록"); yield return Wait(); Press(Row(Data.name)); yield return Wait();
        Require(JsonUtility.ToJson(Data) == saved && Data.planImageBase64 == encoded &&
            Get<Transform>("world").Find("AI floorplan") != null && !Get<bool>("planAnalyzing"),
            "AI geometry, scale and furniture reload without another inference");
        // The imported-room route used to place every additional chair at the same room anchor.
        yield return CheckFourChairs(3);
        yield return CheckStackedChairRecovery();
        Press("기기에 저장"); yield return Wait();
        saved = JsonUtility.ToJson(Data);
        Press("방 치수 수정"); yield return Wait();
        Require(Get<int>("screen") == 2, "Room edit opens analyzed plan calibration");
        Press("이전"); yield return Wait();
        Require(Get<int>("screen") == 4 && JsonUtility.ToJson(Data) == saved && Data.planImageBase64 == encoded,
            "Back from plan editing keeps the repaired chair placements and image intact");
        Press("방 치수 수정"); yield return Wait();
        Press("구성 방법 다시 선택"); yield return Wait();
        Press("도면 없이 직접 만들기"); yield return Wait();
        Require(Get<int>("screen") == 14 && Data.roomInput == "manual" && Data.planImageBase64 == encoded,
            "Switching to manual mode preserves imported image for later reuse");
        Data.furniture.Clear();
        yield return CheckManualBuilder();
        Require(Get<Transform>("world").Find("AI floorplan")==null, "Manual route does not render retained AI geometry");
    }
    static IEnumerator CheckEditorBack()
    {
        string saved = JsonUtility.ToJson(Data);
        Press("방 치수 수정"); yield return Wait();
        Require(Get<int>("screen") == 14, "Manual project room edit opens the correct shape");
        Press("이전"); yield return Wait();
        Require(Get<int>("screen") == 4 && JsonUtility.ToJson(Data) == saved, "Back from dimension editing keeps all furniture placements");
        Press("추가"); yield return Wait(); Press("이전"); yield return Wait();
        Require(Get<int>("screen") == 4 && JsonUtility.ToJson(Data) == saved, "Back from adding furniture returns to existing placement");
        Press("AR로 확인"); yield return Wait();
        Require(Get<int>("screen") == 13 && Button("가구 하나 AR") != null && Button("배치 전체 AR") != null,
            "AR entry offers single furniture and the whole layout separately");
        Press("이전"); yield return Wait();
        Require(Get<int>("screen") == 4 && JsonUtility.ToJson(Data) == saved, "Back from AR preparation preserves project and returns to editor");
        Press("AR로 확인"); yield return Wait(); Press("배치 전체 AR"); yield return Wait();
        Invoke<object>("Go", 7); Invoke<object>("Go", 8);
        Invoke<object>("ARChanged"); yield return Wait();
        Require(Get<int>("screen") == 7, "Missing AR tracking returns to alignment using shared navigation");
        yield return Escape();
        Require(Get<int>("screen") == 6 && !Get<RoomARSession>("ar").Live, "Escape after tracking loss releases AR and reaches preparation");
        Press("이전"); yield return Wait();
        Require(Get<int>("screen") == 13, $"Back from whole-layout AR returns to the mode picker (screen={Get<int>("screen")})");
        Press("이전"); yield return Wait();
        Require(Get<int>("screen") == 4, $"Back from the mode picker returns to placement (screen={Get<int>("screen")})");
        Require(JsonUtility.ToJson(Data) == saved, "AR tracking loss preserves saved furniture poses");
        Press("AR로 확인"); yield return Wait(); Press("배치 전체 AR"); yield return Wait();
        Invoke<object>("Go", 7); Invoke<object>("Go", 8); Invoke<object>("Go", 9);
        yield return Escape();
        Require(Get<int>("screen") == 4, "Completed AR does not return to an ended camera step");
        FurnitureDetails(true);
        float oldX = Data.furniture[0].x;
        Number("가로 X (m)", oldX + .2f); yield return Wait();
        FurnitureDetails(false);
        string dirtyJson = JsonUtility.ToJson(Data);
        Press("목록"); yield return Wait();
        Require(Get<int>("screen") == 12 && JsonUtility.ToJson(Data) == dirtyJson, "Leaving edited placement offers save/discard without erasing data");
        Press("이전"); yield return Wait();
        Require(Get<int>("screen") == 4 && Get<bool>("dirty") && JsonUtility.ToJson(Data) == dirtyJson,
            "Back cancels leave confirmation and retains unsaved furniture change");
        FurnitureDetails(true); Number("가로 X (m)", oldX); FurnitureDetails(false); Press("기기에 저장"); yield return Wait();
    }
    static IEnumerator CheckARRehearsal()
    {
        var selectedItem = Data.furniture[0];
        var originalSize = new Vector3(selectedItem.w, selectedItem.h, selectedItem.d);
        var revision = Data.arRevision;
        Press("AR로 확인"); yield return Wait();
        Press("가구 하나 AR"); yield return Wait();
        Require(Get<bool>("singleFurnitureAR") && Get<int>("screen") == 6, "Single AR uses the selected furniture");
        bool testQR = Array.IndexOf(Environment.GetCommandLineArgs(), "--phone-ar-check") >= 0;
        if (testQR) yield return CheckPhoneQR("16-phone-camera-ar-qr");
        Press("이전"); yield return Wait();
        Press("배치 전체 AR"); yield return Wait();
        Require(!Get<bool>("singleFurnitureAR") && Get<int>("screen") == 6, "Whole-layout AR opens independently");
#if UNITY_EDITOR_OSX
        CheckPhoneLayoutGeometry();
#endif
        if (testQR) yield return CheckPhoneQR("17-layout-camera-ar-qr");
        Press("AR 배치 연습 시작"); yield return Wait();
        var session = Get<RoomARSession>("ar");
        Require(session.IsRehearsal && session.Live && session.FloorCount == 1, "Rehearsal provides a virtual floor without opening the camera");
        Press("기준점 맞추기"); yield return Wait();
        var corner = new Vector3(.45f, 0f, Data.d - .3f);
        session.AimRehearsal(session.Camera.WorldToScreenPoint(corner));
        Press("기준 모서리 지정"); yield return Wait();
        session.AimRehearsal(session.Camera.WorldToScreenPoint(corner + Vector3.right));
        Press("깊이 방향 벽 지정"); yield return Wait();
        Press("외곽 확인 · 가구 표시"); yield return Wait();
        var world = Get<Transform>("world");
        Require(world.parent == session.Placement && world.localScale == Vector3.one &&
                Get<List<GameObject>>("models").All(m => m.GetComponentInChildren<MeshFilter>().name == "Visual mesh"),
            "AR placement attaches original furniture meshes to a unit-scale aligned origin");
        yield return CheckDuplicateARSelection();
        yield return CheckARItemDrag(session);
        var hit = session.Placement.TransformPoint(new Vector3(.75f, 0, .7f));
        session.AimRehearsal(session.Camera.WorldToScreenPoint(hit));
        Press("선택한 바닥 위치로 이동"); yield return Wait();
        Require(Vector2.Distance(new Vector2(selectedItem.x, selectedItem.z), new Vector2(.75f,.7f)) < .01f,
            "Moving to aimed floor uses the rotated room coordinate system");
        var yaw = selectedItem.yaw;
        Press("45° 회전"); yield return Wait();
        Require(Mathf.Abs(Mathf.DeltaAngle(yaw + 45,selectedItem.yaw)) < .01f &&
                Vector3.Distance(originalSize,new Vector3(selectedItem.w, selectedItem.h, selectedItem.d)) < .001f,
            "AR rotation preserves the registered furniture size");
        Press("기준점 다시 맞추기"); yield return Wait();
        Require(!session.Aligned && !session.HasCorner && Get<int>("screen") == 7, "Realignment releases the old guide and returns to the corner step");
        Press("기준 모서리 지정"); yield return Wait();
        Press("깊이 방향 벽 지정"); yield return Wait();
        Press("외곽 확인 · 가구 표시"); yield return Wait();
        yield return Shot("15-ar-placement-rehearsal");
        Press("연습 배치 저장"); yield return Wait();
        Require(Get<int>("screen") == 9 && !session.Live && Data.arRevision == revision && !Get<bool>("dirty"),
            "Rehearsal saves edits without recording a physical AR check");
        Press("배치 편집으로"); yield return Wait();
        Require(world != null && world.parent == null && Get<List<GameObject>>("models").Count == Data.furniture.Count,
            "Leaving rehearsal restores all furniture in the editor");
    }
    static IEnumerator CheckDuplicateARSelection()
    {
        var first = Data.furniture[0];
        var original = Data.furniture[1];
        var second = JsonUtility.FromJson<FurnitureData>(JsonUtility.ToJson(first));
        second.x = original.x; second.z = original.z; second.yaw = 0;
        string firstPose = JsonUtility.ToJson(first);
        bool wasExpanded = Get<bool>("arEditExpanded");
        try {
            Data.furniture[1] = second;
            Invoke<object>("Draw"); yield return Wait();
            var chip = Root.Q<Button>("ar-choice-" + second.id);
            Press(chip); yield return Wait();
            Require(Get<int>("selected") == 1 && Button(first.name + " 1") != null,
                "Numbered AR chips distinguish two instances of the exact same chair");
            if (!wasExpanded) { Press("위치·회전 수정"); yield return Wait(); }
            float target = second.x + .08f;
            Number("가로 X (m)", target); yield return Wait();
            Require(Math.Abs(second.x - target) < .001f && JsonUtility.ToJson(first) == firstPose &&
                Math.Abs(Get<List<GameObject>>("models")[1].transform.localPosition.x - target) < .001f,
                "Moving the second identical chair updates only that instance and its rendered model");
        } finally {
            Data.furniture[1] = original;
            if (!wasExpanded && Get<bool>("arEditExpanded")) Press("위치·회전 접기");
            Invoke<object>("Draw");
        }
        yield return Wait();
    }

    static IEnumerator CheckPhoneQR(string screenshot)
    {
        var qr = Root.Q<Image>("phone-ar-qr");
        Require(qr != null, "Phone AR handoff offered: " + screenshot);
        float deadline = Time.realtimeSinceStartup + 45;
        while (!Root.Query<Button>().ToList().Any(b => b.text == "Wi-Fi 연결 다시 확인") &&
               Time.realtimeSinceStartup < deadline) yield return Wait(.15f);
        Require(Button("Wi-Fi 연결 다시 확인") != null, "Can refresh the Wi-Fi QR on the same screen");
        if (qr.image == null) {
            Require(qr.style.display.value == DisplayStyle.None &&
                Button("휴대폰 링크 복사").style.display.value == DisplayStyle.None,
                "USB-only mode does not advertise a loopback link or QR to Wi-Fi phones");
            Button("Android USB용 QR 표시").GetFirstAncestorOfType<Foldout>().value = true;
            yield return Wait();
            Press("Android USB용 QR 표시");
            while (qr.image == null && Time.realtimeSinceStartup < deadline) yield return Wait(.15f);
            Require(Button("Android USB 링크 복사") != null, "Explicit USB selection offers the USB link");
        }
        Require(qr.image != null && qr.image.width >= 150, "Phone AR relay returned QR: " + screenshot);
        yield return Shot(screenshot);
    }

#if UNITY_EDITOR_OSX
    static void CheckPhoneLayoutGeometry()
    {
        var submission = Invoke<object>("PhoneLayoutSubmission");
        var fields = submission.GetType();
        var mesh = VisualMeshBinary.Read(Convert.FromBase64String((string)fields.GetField("meshBase64").GetValue(submission)));
        var world = Get<Transform>("world");
        Bounds bounds = default;
        Vector3 originShift = default;
        var layout = fields.GetField("layout").GetValue(submission);
        var instances = (Array)layout.GetType().GetField("items").GetValue(layout);
        var appearance = fields.GetField("appearance").GetValue(submission);
        var palette = (string[])appearance.GetType().GetField("palette").GetValue(appearance);
        var slots = Convert.FromBase64String((string)appearance.GetType().GetField("faceMaterials").GetValue(appearance));
        Require(palette.Length > 0 && (slots.Length == mesh.Indices.Length / 3 || slots.Length == 0 && palette.Length == 1),
            "Whole-room QR contains a material for each exported face");
        var catalog = Products;
        var visible = Data.furniture.Where(f => !f.removed).ToArray();
        Require(instances.Length == visible.Length, "Layout metadata contains exactly the displayed furniture instances");
        int offset = 0, indexCount = 0, instance = 0;
        float error = 0;
        foreach (var model in Get<List<GameObject>>("models")) {
            int first = indexCount / 3;
            int vertexStart = offset;
            foreach (var part in model.GetComponentsInChildren<MeshFilter>(true)) {
                var vertices = part.sharedMesh.vertices;
                indexCount += part.sharedMesh.triangles.Length;
                foreach (var vertex in vertices) {
                    var expected = world.InverseTransformPoint(part.transform.TransformPoint(vertex));
                    var actual = new Vector3(mesh.Coordinates[offset*3], mesh.Coordinates[offset*3+1], mesh.Coordinates[offset*3+2]);
                    if (offset == 0) { bounds = new Bounds(expected, Vector3.zero); originShift = expected - actual; }
                    bounds.Encapsulate(expected);
                    error = Mathf.Max(error, (actual + originShift - expected).magnitude);
                    offset++;
                }
            }
            var item = visible[instance];
            var product = catalog.FirstOrDefault(p => p.id == item.catalogId);
            var finish = FurnitureAppearance.ForMesh(product?.visualMeshSha256);
            if (finish != null && string.IsNullOrEmpty(item.registeredMeshSha256)) {
                var raw = VisualMeshBinary.Read(FurnitureVisualMeshes.ReadSource(product));
                var swatches = Array.ConvertAll(finish.Colors, c => "#" + ColorUtility.ToHtmlStringRGB(c));
                bool matches = indexCount - 3*first == raw.Indices.Length;
                for (int j = 0; matches && j < raw.Indices.Length; j += 3) {
                    int slot = slots.Length == 0 ? 0 : slots[first + j/3];
                    matches = string.Equals(palette[slot], swatches[finish.FaceMaterials?[j/3] ?? 0], StringComparison.OrdinalIgnoreCase);
                    for (int k = 0; k < 3 && matches; k++)
                        matches = mesh.Indices[3*first+j+k] == vertexStart+raw.Indices[j+k];
                }
                Require(matches, product.id + " carries its exact original face colors in the combined QR");
            }
            var entry = instances.GetValue(instance++);
            var type = entry.GetType();
            float Value(string key) => (float)type.GetField(key).GetValue(entry);
            Require((int)type.GetField("firstTriangle").GetValue(entry) == first &&
                (int)type.GetField("triangleCount").GetValue(entry) == indexCount/3 - first &&
                (string)type.GetField("name").GetValue(entry) == item.name &&
                Vector2.Distance(new Vector2(Value("x"),Value("z")),new Vector2(item.x-originShift.x,item.z-originShift.z)) < .0001f &&
                Mathf.Abs(Mathf.DeltaAngle(Value("yaw"),item.yaw)) < .001f &&
                Mathf.Approximately(Value("width"),item.w) && Mathf.Approximately(Value("depth"),item.d),
                "QR retains each separate mesh slice, physical dimensions and instance pose: " + instance);
        }
        var floor = layout.GetType().GetField("floor").GetValue(layout);
        var outline = (Array)floor.GetType().GetField("outline").GetValue(floor);
        var expectedOutline = ManualRoomGeometry.Points(Data);
        Require(outline.Length == expectedOutline.Length && Enumerable.Range(0,outline.Length).All(i => {
            var point = outline.GetValue(i);
            var type = point.GetType();
            var exported = new Vector2((float)type.GetField("x").GetValue(point), (float)type.GetField("z").GetValue(point));
            return Vector2.Distance(exported + new Vector2(originShift.x,originShift.z),expectedOutline[i]) < .0001f;
        }), "Local QR floor and furniture use the same pivot and metre scale");
        Require(offset == mesh.VertexCount && indexCount == mesh.Indices.Length && error < .0001f,
            "Layout QR contains every displayed furniture mesh at its authored relative pose and size");
        var dimensions = new Vector3((int)fields.GetField("widthMm").GetValue(submission),
            (int)fields.GetField("heightMm").GetValue(submission), (int)fields.GetField("depthMm").GetValue(submission));
        Require((dimensions - bounds.size * 1000).magnitude < 1f, "Layout QR uses measured group dimensions in millimetres");
        var source = Data.roomInput; var originalPlan = Data.floorplan;
        try {
            Data.roomInput = "plan";
            Data.floorplan = new AnalyzedFloorplan { schema = "room-ar-floorplan/1", width = 3, depth = 3,
                rooms = new[] { new PlanRegion { rectangles = new[] {
                    new PlanRect { x=0,z=0,w=3,d=1 }, new PlanRect { x=0,z=2,w=3,d=1 },
                    new PlanRect { x=0,z=0,w=1,d=3 }, new PlanRect { x=2,z=0,w=1,d=3 }
                } } }
            };
            var local = Invoke<object>("PhoneLayoutFloor", originShift);
            var rects = (Array)local.GetType().GetField("rects").GetValue(local);
            float metres = Data.w / 3;
            var covered = new int[3,3];
            foreach (var r in rects) {
                float Val(string key) => (float)r.GetType().GetField(key).GetValue(r);
                int x = Mathf.RoundToInt((Val("x")+originShift.x)/metres), z = Mathf.RoundToInt((Val("z")+originShift.z)/metres);
                int w = Mathf.RoundToInt(Val("width")/metres), d = Mathf.RoundToInt(Val("depth")/metres);
                for (int j=z;j<z+d;j++) for (int i=x;i<x+w;i++) covered[i,j]++;
            }
            Require(covered.Cast<int>().Count(v => v==1) == 8 && covered[1,1] == 0,
                "Local layout QR merges overlapping analyzed regions and leaves its floor hole empty");
        } finally { Data.roomInput = source; Data.floorplan = originalPlan; }
    }
#endif

    static VisualElement Preview => Root.Q("placement-preview") ?? Root.Q("catalog-room-preview");
    static IEnumerator Escape()
    {
        var originalSettings = InputSystem.settings;
        var testSettings = UnityEngine.Object.Instantiate(originalSettings);
        testSettings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
        testSettings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
        var back = Get<InputAction>("backAction");
        Keyboard keyboard = null;
        int receivedFrame = -1;
        void OnBack(InputAction.CallbackContext e) {
            if (e.control.device == keyboard) receivedFrame = Time.frameCount;
        }
        try {
            // Play runs in a separate editor window. Route the test device to its player
            // even if the user returns to another app, and observe the real Back binding.
            InputSystem.settings = testSettings;
            keyboard = InputSystem.AddDevice<Keyboard>();
            back.performed += OnBack;
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(UnityEngine.InputSystem.Key.Escape));
            double timeout = EditorApplication.timeSinceStartup + 5;
            while (receivedFrame < 0 || Time.frameCount <= receivedFrame + 1) {
                if (EditorApplication.timeSinceStartup > timeout)
                    throw new TimeoutException($"Play did not process Escape (screen={Get<int>("screen")}, receivedFrame={receivedFrame}, frame={Time.frameCount})");
                yield return null;
            }
            InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            while (keyboard.escapeKey.isPressed) {
                if (EditorApplication.timeSinceStartup > timeout) throw new TimeoutException("Play did not release Escape");
                yield return null;
            }
        } finally {
            back.performed -= OnBack;
            if (keyboard != null) InputSystem.RemoveDevice(keyboard);
            InputSystem.settings = originalSettings;
            UnityEngine.Object.Destroy(testSettings);
        }
    }
    static T Invoke<T>(string method, params object[] args) =>
        (T)typeof(RoomPrototype).GetMethod(method, Fields).Invoke(app, args);
    static Vector2 MeshPoint(int index)
    {
        var modelIndex = Get<List<int>>("modelIndices").IndexOf(index);
        var filter = Get<List<GameObject>>("models")[modelIndex].GetComponentInChildren<MeshFilter>();
        var mesh = filter.sharedMesh; var vertices = mesh.vertices; var triangles = mesh.triangles;
        var camera = Get<Camera>("cam"); var rect = Preview.contentRect;
        for (int i = 0; i < triangles.Length; i += 63) {
            var point = filter.transform.TransformPoint((vertices[triangles[i]] + vertices[triangles[i + 1]] + vertices[triangles[i + 2]]) / 3);
            var vp = camera.WorldToViewportPoint(point);
            if (vp.z <= 0 || vp.x < .02f || vp.x > .98f || vp.y < .02f || vp.y > .98f) continue;
            Vector2 panel = Preview.LocalToWorld(new Vector2(rect.x + rect.width * vp.x, rect.y + rect.height * (1 - vp.y)));
            if (Invoke<int>("PickFurniture", panel) == index) return panel;
        }
        throw new Exception($"No visible surface point for furniture {index} at {filter.transform.position}; " +
            $"preview={rect}, zoom={Get<float>("previewZoom")}, pan={Get<Vector3>("previewPan")}");
    }
    static void SetPointerIsolation(VisualElement target)
    {
        // The test drives the actual runtime panel. Physical trackpad scrolling or mouse
        // movement over its Game view must not move the camera or a captured test drag.
        if (target != null) {
            inputRoot = target;
            inputRoot.RegisterCallback<PointerDownEvent>(FilterPointer, TrickleDown.TrickleDown);
            inputRoot.RegisterCallback<PointerMoveEvent>(FilterPointer, TrickleDown.TrickleDown);
            inputRoot.RegisterCallback<PointerUpEvent>(FilterPointer, TrickleDown.TrickleDown);
            inputRoot.RegisterCallback<WheelEvent>(FilterPointer, TrickleDown.TrickleDown);
        } else if (inputRoot != null) {
            inputRoot.UnregisterCallback<PointerDownEvent>(FilterPointer, TrickleDown.TrickleDown);
            inputRoot.UnregisterCallback<PointerMoveEvent>(FilterPointer, TrickleDown.TrickleDown);
            inputRoot.UnregisterCallback<PointerUpEvent>(FilterPointer, TrickleDown.TrickleDown);
            inputRoot.UnregisterCallback<WheelEvent>(FilterPointer, TrickleDown.TrickleDown);
            inputRoot = null;
        }
    }
    static void FilterPointer(EventBase e)
    {
        if (e != scriptedPointerEvent) e.StopImmediatePropagation();
    }
    static void SendPointerEvent(VisualElement target, EventBase e)
    {
        scriptedPointerEvent = e;
        try { e.target = target; target.SendEvent(e); }
        finally { scriptedPointerEvent = null; }
    }
    static void Pointer(EventType type, Vector2 position, int button = 0, VisualElement target = null)
    {
        var source = new Event { type = type, mousePosition = position, button = button };
        EventBase e = type == EventType.MouseDown ? PointerDownEvent.GetPooled(source)
            : type == EventType.MouseUp ? PointerUpEvent.GetPooled(source) : PointerMoveEvent.GetPooled(source);
        using (e) SendPointerEvent(target ?? Preview, e);
    }
    static void Wheel(Vector2 point, float delta)
    {
        using var e = WheelEvent.GetPooled(new Event { type = EventType.ScrollWheel, mousePosition = point, delta = new Vector2(0, delta) });
        SendPointerEvent(Preview, e);
    }
    static void PressKey(KeyCode key)
    {
        using var e = KeyDownEvent.GetPooled('\0', key, EventModifiers.None);
        e.target = Preview; Preview.SendEvent(e);
    }
    static IEnumerator CheckPreviewGestures()
    {
        var f = Data.furniture[1]; var camera = Get<Camera>("cam");
        var dimensions = new Vector3(f.w, f.h, f.d);
        Press("기기에 저장"); yield return Wait();
        FurnitureDetails(false); yield return Wait();
        Require(!Get<bool>("dirty"), "Collapsing furniture details does not change the saved project");
        Press("전체 보기"); yield return Wait();
        var point = MeshPoint(1); var old = new Vector2(f.x, f.z);
        var model = Get<List<GameObject>>("models")[1];
        var mesh = model.GetComponentInChildren<MeshFilter>().sharedMesh;
        Pointer(EventType.MouseDown, point); yield return Wait();
        Require(Get<int>("selected") == 1 && !Get<bool>("dirty"), "Click selects visible furniture without changing saved data");
        Require(Preview.HasPointerCapture(PointerId.mousePointerId), "Preview captures mouse during drag");
        Pointer(EventType.MouseDrag, point + new Vector2(18, 12)); yield return Wait();
        Pointer(EventType.MouseUp, point + new Vector2(18, 12)); yield return Wait();
        Require(Vector2.Distance(old, new Vector2(f.x, f.z)) > .05f && Get<bool>("dirty"), "3D pointer drag changes furniture position and marks unsaved");
        Require(model == Get<List<GameObject>>("models")[1] && mesh == model.GetComponentInChildren<MeshFilter>().sharedMesh,
            "Dragging preserves model and shared mesh instead of rebuilding them");
        Require(Vector3.Distance(model.transform.localPosition, new Vector3(f.x, 0, f.z)) < .0001f,
            "Dragged model stays on floor and matches serialized coordinates");
        Require(!Preview.HasPointerCapture(PointerId.mousePointerId), "Mouse release ends drag capture");
        FurnitureDetails(true); yield return Wait();
        Press("위치 · 회전"); yield return Wait();
        Require(Mathf.Abs(Root.Q<FloatField>("가로 X (m)").value - f.x) < .0001f &&
            Mathf.Abs(Root.Q<FloatField>("세로 Z (m)").value - f.z) < .0001f, "Drag updates numeric position controls");
        FurnitureDetails(false); yield return Wait();
        yield return Shot("07-drag-3d");

        Press("평면"); yield return Wait();
        point = MeshPoint(1); old = new Vector2(f.x, f.z);
        Pointer(EventType.MouseDown, point); Pointer(EventType.MouseDrag, point + new Vector2(12, -9));
        Pointer(EventType.MouseUp, point + new Vector2(12, -9)); yield return Wait();
        Require(f.x > old.x && f.z > old.y, "Plan-view drag maps screen right/up to room X/Z");
        yield return Shot("08-drag-plan");
        Press("3D"); yield return Wait();

        Press("기기에 저장"); yield return Wait();
        string beforeView = JsonUtility.ToJson(Data);
        float size = camera.orthographicSize;
        point = MeshPoint(1); Wheel(point, -3); yield return Wait();
        Require(camera.orthographicSize < size, "Mouse wheel zooms camera in");
        Wheel(point, 3); yield return Wait();
        Require(Mathf.Abs(camera.orthographicSize - size) < .0001f, "Opposite mouse wheel restores zoom");
        Press("+"); yield return Wait();
        Require(camera.orthographicSize < size, "Zoom in button works");
        Press("−"); yield return Wait();
        Require(Mathf.Abs(camera.orthographicSize - size) < .0001f, "Zoom out button works");
        for (int i = 0; i < 18; i++) Press("+");
        Require(Get<float>("previewZoom") <= 6, "Zoom has a finite upper limit");
        Press("전체 보기"); yield return Wait();
        Require(Get<float>("previewZoom") == 1 && Get<Vector3>("previewPan") == Vector3.zero, "Fit view resets zoom and pan");
        var blank = Preview.LocalToWorld(new Vector2(12, 12));
        Require(Invoke<int>("PickFurniture", blank) == -1, "Empty preview area is not a furniture hit");
        var initialRotation = camera.transform.rotation;
        Pointer(EventType.MouseDown, blank); Pointer(EventType.MouseDrag, blank + new Vector2(20, 8));
        Pointer(EventType.MouseUp, blank + new Vector2(20, 8)); yield return Wait();
        Require(Quaternion.Angle(camera.transform.rotation, initialRotation) > 1 && Get<Vector3>("previewPan") == Vector3.zero,
            "Dragging empty 3D space orbits the room without switching tools");
        Pointer(EventType.MouseDown, blank, 2); Pointer(EventType.MouseDrag, blank + new Vector2(20, 8), 2);
        Pointer(EventType.MouseUp, blank + new Vector2(20, 8), 2); yield return Wait();
        Require(Get<Vector3>("previewPan").sqrMagnitude > .01f, "Middle dragging pans the 3D camera");
        Require(JsonUtility.ToJson(Data) == beforeView && !Get<bool>("dirty"), "Zoom, orbit and pan leave furniture and save revision intact");
        Press("전체 보기"); yield return Wait();

        var originalPosition = camera.transform.position;
        var originalRotation = camera.transform.rotation;
        int originalSelection = Get<int>("selected");
        Press("보기 옵션"); yield return Wait();
        var orbit = Root.Q<Button>("room-orbit-toggle");
        Require(orbit != null && orbit.enabledInHierarchy, "The placement viewport offers a room orbit control");
        Press(orbit); yield return Wait();
        point = MeshPoint(1);
        var end = point + new Vector2(60, 24);
        Pointer(EventType.MouseDown, point); Pointer(EventType.MouseDrag, end);
        Pointer(EventType.MouseUp, end); yield return Wait();
        Require(Quaternion.Angle(originalRotation, camera.transform.rotation) > 5f &&
            Vector3.Distance(originalPosition, camera.transform.position) > .1f,
            "Dragging over a chair or desk in room orbit mode moves and turns the actual preview camera");
        Require(JsonUtility.ToJson(Data) == beforeView && !Get<bool>("dirty") &&
            Get<int>("selected") == originalSelection && !Preview.HasPointerCapture(PointerId.mousePointerId),
            "Room orbit leaves every furniture pose, selection and save revision intact");
        yield return Shot("25-orbited-room");
        Press("전체 보기"); yield return Wait();
        Require(Vector3.Distance(camera.transform.position, originalPosition) < .001f &&
            Quaternion.Angle(originalRotation, camera.transform.rotation) < .1f,
            "Fit view restores the initial room camera after orbit");

        point = MeshPoint(1); old = new Vector2(f.x, f.z);
        Pointer(EventType.MouseDown, point); Pointer(EventType.MouseDrag, point + new Vector2(20, -12)); PressKey(KeyCode.Escape);
        yield return Wait();
        Require(Vector2.Distance(old, new Vector2(f.x, f.z)) < .0001f && !Get<bool>("dirty"), "Escape cancels drag and restores prior unsaved state");
        Require(!Preview.HasPointerCapture(PointerId.mousePointerId), "Escape releases pointer capture");

        float yaw = f.yaw;
        Press("+15°"); yield return Wait();
        Require(Mathf.Abs(Mathf.DeltaAngle(yaw + 15, f.yaw)) < .001f, "Quick rotation button turns selected furniture 15 degrees");
        FurnitureDetails(true);
        Root.Q<Slider>("furniture-rotation").value = 120; yield return Wait();
        Require(Mathf.Abs(Mathf.DeltaAngle(120, f.yaw)) < .001f && Mathf.Abs(Root.Q<FloatField>("회전 (°)").value - f.yaw) < .001f,
            "Rotation slider synchronizes serialized angle and numeric input");
        FurnitureDetails(false); yield return Wait();
        point = MeshPoint(1); yaw = f.yaw;
        Pointer(EventType.MouseDown, point, 1); Pointer(EventType.MouseDrag, point + new Vector2(24, 0), 1);
        Pointer(EventType.MouseUp, point + new Vector2(24, 0), 1); yield return Wait();
        Require(Mathf.Abs(Mathf.DeltaAngle(yaw + 18, f.yaw)) < .001f, "Right mouse drag rotates furniture");
        yaw = f.yaw; Preview.Focus(); PressKey(KeyCode.Q); yield return Wait();
        Require(Mathf.Abs(Mathf.DeltaAngle(yaw - 15, f.yaw)) < .001f, "Q keyboard shortcut rotates preview selection");
        Require(Vector3.Distance(dimensions, new Vector3(f.w, f.h, f.d)) < .0001f, "All direct manipulation preserves product dimensions");
        Require(Quaternion.Angle(Get<List<GameObject>>("models")[1].transform.localRotation, Quaternion.Euler(0, f.yaw, 0)) < .001f,
            "Rotation controls update visible mesh transform");
        yield return Shot("09-rotation");
        Press("기기에 저장"); yield return Wait();
        var saved = JsonUtility.FromJson<RoomData>(File.ReadAllText(ownSaves[0]));
        Require(saved.furniture[1].x == f.x && saved.furniture[1].z == f.z && saved.furniture[1].yaw == f.yaw,
            "Mouse placement and rotation persist through existing Save button");
        CheckPickingGap();
    }
    static void CheckPickingGap()
    {
        // Two triangles with empty space between them: an outer bounding box alone must not select the gap.
        var go = new GameObject("Picking test temporary"); var mesh = new Mesh();
        try {
            go.transform.position = new Vector3(100, 0, 0); go.transform.rotation = Quaternion.Euler(0, 28, 0);
            go.transform.localScale = new Vector3(2, 1, .7f);
            mesh.vertices = new[] { new Vector3(-2, -1, 0), new Vector3(-1, -1, 0), new Vector3(-1.5f, 1, 0),
                new Vector3(1, -1, 0), new Vector3(2, -1, 0), new Vector3(1.5f, 1, 0) };
            mesh.triangles = new[] { 0, 1, 2, 3, 4, 5 }; mesh.RecalculateBounds();
            var filter = go.AddComponent<MeshFilter>(); filter.sharedMesh = mesh; go.AddComponent<MeshRenderer>();
            var direction = go.transform.TransformDirection(Vector3.forward);
            var hole = new Ray(go.transform.TransformPoint(new Vector3(0, 0, -5)), direction);
            var hit = new Ray(go.transform.TransformPoint(new Vector3(1.5f, 0, -5)), direction);
            Require(!PreviewMeshPicking.Intersect(hole, filter, 100, out _), "Picking preserves empty gaps inside furniture bounds");
            Require(PreviewMeshPicking.Intersect(hit, filter, 100, out float distance) && Mathf.Abs(distance - 3.5f) < .001f,
                "Triangle picking handles rotated nonuniform scale and world distance");
            Require(go.GetComponent<Collider>() == null, "Triangle picking requires no collider");
        } finally { UnityEngine.Object.DestroyImmediate(go); UnityEngine.Object.DestroyImmediate(mesh); }
    }

    static IEnumerator Shot(string name)
    {
        yield return Wait(.8f);
        // Capture the real Game view without rebuilding UIDocument's runtime panel.
        // Changing PanelSettings.targetTexture after Start invalidates cached UI references.
        var path = Path.Combine(output, name + ".png");
        if (File.Exists(path)) File.Delete(path);
        ScreenCapture.CaptureScreenshot(path);
        yield return Wait(1);
        Require(File.Exists(path) && new FileInfo(path).Length > 1024, "Game view screenshot saved: " + name);
        var camera = Get<Camera>("cam");
        if (camera.enabled && camera.targetTexture != null)
            WritePng(camera.targetTexture, Path.Combine(output, name + "-viewport.png"));
    }
    static void WritePng(RenderTexture source, string path)
    {
        var previous = RenderTexture.active;
        var texture = new Texture2D(source.width, source.height, TextureFormat.RGBA32, false);
        try {
            RenderTexture.active = source;
            texture.ReadPixels(new Rect(0, 0, source.width, source.height), 0, 0); texture.Apply();
            var pixels = texture.GetPixels32(); var first = pixels[0];
            if (!pixels.Any(p => p.r != first.r || p.g != first.g || p.b != first.b))
                throw new Exception("Rendered image is blank: " + path);
            File.WriteAllBytes(path, texture.EncodeToPNG());
        } finally { RenderTexture.active = previous; UnityEngine.Object.Destroy(texture); }
    }
    static void Finish(Exception error)
    {
        SetPointerIsolation(null);
        EditorApplication.update -= Tick;
        Application.logMessageReceived -= OnLog;
        if (error == null && errors.Count > 0) error = new Exception("Unity emitted runtime errors");
        foreach (var file in ownSaves) foreach (var suffix in new[] { "", ".tmp", ".bak" })
            if (File.Exists(file + suffix)) File.Delete(file + suffix);
        File.WriteAllText(Path.Combine(output, "result.json"), JsonUtility.ToJson(new Result {
            status = error == null ? "PASS" : "FAIL", unityVersion = Application.unityVersion,
            utc = DateTime.UtcNow.ToString("O"), assertions = passes.ToArray(), runtimeErrors = errors.ToArray(),
            error = error?.ToString(), evidence = "Real Unity Editor Play mode, actual UI Toolkit submit/change events, actual Mesh/Renderer objects and render textures. Automated interaction; not physical mouse or device testing."
        }, true));
        SessionState.SetInt(Key + "exit", error == null ? 0 : 1);
        Debug.Log("MESH PLAY CHECK " + (error == null ? "PASS" : "FAIL") + ": " + output + " " + error);
        steps.Clear(); EditorApplication.isPlaying = false;
    }
}
