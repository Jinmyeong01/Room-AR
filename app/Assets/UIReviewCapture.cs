#if UNITY_STANDALONE_WIN && DEVELOPMENT_BUILD
using System;
using System.Collections;
using System.IO;
using System.Reflection;
using UnityEngine;
using UnityEngine.UIElements;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

public class UIReviewCapture : MonoBehaviour
{
    RoomPrototype app;
    string output;
    RenderTexture uiTexture;
    const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot()
    {
        var args = Environment.GetCommandLineArgs();
        int i = Array.IndexOf(args, "--ui-review");
        if (i >= 0 && i + 1 < args.Length) {
            Application.runInBackground = true;
            var capture = new GameObject("UI review capture").AddComponent<UIReviewCapture>();
            capture.output = args[i + 1];
        }
    }
    object Call(string name, params object[] args) => typeof(RoomPrototype).GetMethod(name, Private).Invoke(app, args);
    void Set(string name, object value) => typeof(RoomPrototype).GetField(name, Private).SetValue(app, value);
    object Get(string name) => typeof(RoomPrototype).GetField(name, Private).GetValue(app);
    void PressControl(string text)
    {
        var root = (VisualElement)Get("root");
        var button = root.Query<Button>().ToList().Find(b => b.text == text);
        Require(button != null, "Control present: " + text);
        PressControl(button);
    }
    void PressControl(Button button)
    {
        button.GetFirstAncestorOfType<ScrollView>()?.ScrollTo(button);
        button.Focus();
        using var ev = NavigationSubmitEvent.GetPooled();
        ev.target = button;
        button.SendEvent(ev);
    }
    IEnumerator Start()
    {
        Directory.CreateDirectory(output);
        yield return new WaitForSeconds(2);
        app = FindFirstObjectByType<RoomPrototype>();
        Application.runInBackground = true;
        uiTexture = new RenderTexture(Screen.width, Screen.height, 24);
        uiTexture.Create();
        app.GetComponent<UIDocument>().panelSettings.targetTexture = uiTexture;
        Call("Go", 1); yield return Shot("01-projects");
        var data = new RoomData { name = "나의 작업실" };
        data.furniture.Add(new FurnitureData());
        data.furniture.Add(new FurnitureData { name = "의자", type = "의자", w = .5f, d = .5f, h = .85f, x = 3f, z = 2.4f });
        Set("data", data); Set("dirty", true);
        Call("Go", 2); yield return Shot("02-room");
        Call("Go", 3); yield return Shot("03-furniture");
        PressControl("배치 편집으로"); yield return Shot("04-editor");
        var editorBody = (VisualElement)Get("body");
        var editorScroll = editorBody.GetFirstAncestorOfType<ScrollView>();
        editorScroll.scrollOffset = new Vector2(0, 250);
        yield return Shot("04-editor-scrolled");
        PressControl("배치 검토"); PressControl("가구 정보 수정"); PressControl("크기"); yield return Shot("04-editor-size");
        var root = (VisualElement)Get("root");
        var widths = root.Query<FloatField>().ToList();
        widths[0].value = 1.5f;
        Require(Mathf.Approximately(data.furniture[0].w, 1.5f), "Width callback updates same furniture");
        PressControl("위치 · 회전");
        var positions = root.Query<FloatField>().ToList();
        positions[0].value = 1.6f; positions[1].value = 1.2f; positions[2].value = 35;
        Require(data.furniture[0].x == 1.6f && data.furniture[0].z == 1.2f && data.furniture[0].yaw == 35, "Position and rotation callbacks");
        string before = JsonUtility.ToJson(data);
        PressControl("배치로 돌아가기"); PressControl("평면");
        Require(before == JsonUtility.ToJson(data), "2D/3D view preserves data");
        yield return Shot("04-editor-plan");
        var chairCard = root.Q<Button>("placed-" + data.furniture[1].id, "placed-choice");
        Require(chairCard != null, "Placement editor has a card for the chair");
        PressControl(chairCard);
        PressControl("배치 검토"); PressControl("가구 정보 수정"); PressControl("가상 제거"); PressControl("배치로 돌아가기");
        Require(data.furniture[1].removed && !data.furniture[0].removed, "Hiding the selected chair preserves the desk");
        yield return Shot("04-editor-removed");
        Call("Go", 5); yield return Shot("05-review");
        int revision = data.layoutRevision;
        Require((bool)Call("Save"), "Save success");
        Require(data.layoutRevision == revision + 1, "Dirty save increments revision");
        string file = Path.Combine(Application.persistentDataPath, data.projectId + ".json");
        var loaded = JsonUtility.FromJson<RoomData>(File.ReadAllText(file));
        Require(JsonUtility.ToJson(data) == JsonUtility.ToJson(loaded), "Save round trip retains IDs, dimensions, transforms, removal, revision");
        Require((bool)Call("Save") && data.layoutRevision == revision + 1, "Unchanged save keeps revision");
        yield return Shot("05-saved");
        Call("Go", 6); yield return Shot("06-ar");
        var ar = (RoomARSession)Get("ar");
        int arRevision = data.arRevision;
        ar.Begin(data.w, data.d);
        yield return new WaitForSeconds(.5f);
        Require(!ar.Live && !ar.Busy && data.arRevision == arRevision, "Unsupported desktop AR preserves data and never claims confirmation");
        yield return Shot("06-ar-unsupported");
        Call("Go", 1); yield return Shot("01-projects-saved");
        // Exercise Android's Escape-equivalent through the actual Input System binding.
        Set("dirty", false); Call("Go", 1); Call("Go", 2);
        var keyboard = UnityEngine.InputSystem.Keyboard.current;
        bool addedKeyboard = keyboard == null;
        if (addedKeyboard) keyboard = UnityEngine.InputSystem.InputSystem.AddDevice<UnityEngine.InputSystem.Keyboard>();
        UnityEngine.InputSystem.InputSystem.QueueStateEvent(keyboard,
            new UnityEngine.InputSystem.LowLevel.KeyboardState(UnityEngine.InputSystem.Key.Escape));
        yield return null; yield return null;
        Require((int)Get("screen") == 1, "Escape input reaches previous screen");
        UnityEngine.InputSystem.InputSystem.QueueStateEvent(keyboard,
            new UnityEngine.InputSystem.LowLevel.KeyboardState());
        yield return null;
        if (addedKeyboard) UnityEngine.InputSystem.InputSystem.RemoveDevice(keyboard);
        Call("Go", 2); Call("Go", 3); Call("Go", 4); Call("Go", 3); Call("HandleBack");
        Require((int)Get("screen") == 4, "Back returns to the actual previous editor without adding another visit");
        Call("Go", 4); Call("Go", 3); Call("HandleBack");
        Require((int)Get("screen") == 4, "Add furniture returns to editor");
        Call("Go", 1); Call("Go", 4); Set("dirty", true);
        string unsaved = JsonUtility.ToJson(data);
        Call("Projects");
        Require((int)Get("screen") == 12, "Unsaved project list asks before leaving");
        yield return Shot("07-back-save-dialog");
        Call("HandleBack");
        Require((int)Get("screen") == 4 && JsonUtility.ToJson(data) == unsaved && (bool)Get("dirty"),
            "Back dismisses dialog without losing edits");
        Set("dirty", false); Call("Go", 6); Call("Go", 7); Call("HandleBack");
        Require((int)Get("screen") == 6 && !ar.Live, "Back to AR preparation releases camera session");
        Call("HandleBack");
        Require((int)Get("screen") == 4, "AR preparation returns to editor");
        Call("Go", 6); Call("Go", 7); Call("Go", 8); Call("Go", 9); Call("HandleBack");
        Require((int)Get("screen") == 4, "AR completion skips ended session");
        Call("Go", 6); Call("Go", 7); Call("Go", 8);
        // Desktop has no valid AR alignment, which exercises tracking-loss fallback.
        Call("ARChanged"); Call("HandleBack");
        Require((int)Get("screen") == 6 && !ar.Live, "Tracking loss keeps back history navigable");
        Call("HandleBack");
        Require((int)Get("screen") == 4, "Back after tracking loss returns to editor");
        File.WriteAllText(Path.Combine(output, "navigation-validation.txt"),
            "PASS: Escape Input System binding; screen history; editor return; unsaved prompt; cancel preserves data; AR back and completed session history. Android hardware/gesture and native keyboard need device verification.");
        File.WriteAllText(Path.Combine(output, "validation.txt"), "PASS: UI numeric callbacks; 2D/3D data invariance; save/reload full JSON; dirty/clean revision behavior.\nScreenshots are Windows player at portrait aspect, not Android device captures.");
        foreach (var suffix in new[] { "", ".bak", ".tmp" }) if (File.Exists(file + suffix)) File.Delete(file + suffix);
        Application.Quit(0);
    }
    IEnumerator Shot(string name)
    {
        yield return new WaitForSeconds(.5f);
        var renderingCamera = (Camera)Get("cam");
        if (renderingCamera.enabled && renderingCamera.targetTexture != null) {
            RenderPipeline.SubmitRenderRequest(renderingCamera, new UniversalRenderPipeline.SingleCameraRequest { destination = renderingCamera.targetTexture });
            ((Image)Get("previewImage")).MarkDirtyRepaint();
        }
        yield return null;
        var preview = (VisualElement)Get("preview");
        var previewImage = (Image)Get("previewImage");
        var camera = (Camera)Get("cam");
        Debug.Log($"UI REVIEW GEOMETRY {name}: preview={preview?.worldBound}, image={previewImage?.worldBound}, texture={previewImage?.image}, cameraEnabled={camera.enabled}, target={camera.targetTexture}");
        RenderTexture.active = uiTexture;
        var image = new Texture2D(Screen.width, Screen.height, TextureFormat.RGB24, false);
        image.ReadPixels(new Rect(0, 0, Screen.width, Screen.height), 0, 0);
        image.Apply();
        RenderTexture.active = null;
        var pixels = image.GetPixels32();
        int stride = (image.width * 3 + 3) & ~3;
        using (var writer = new BinaryWriter(File.Create(Path.Combine(output, name + ".bmp")))) {
            writer.Write((ushort)0x4d42); writer.Write(54 + stride * image.height);
            writer.Write(0); writer.Write(54); writer.Write(40);
            writer.Write(image.width); writer.Write(image.height);
            writer.Write((ushort)1); writer.Write((ushort)24);
            writer.Write(0); writer.Write(stride * image.height);
            writer.Write(2835); writer.Write(2835); writer.Write(0); writer.Write(0);
            for (int y = 0; y < image.height; y++) {
                for (int x = 0; x < image.width; x++) {
                    var c = pixels[y * image.width + x]; writer.Write(c.b); writer.Write(c.g); writer.Write(c.r);
                }
                for (int p = image.width * 3; p < stride; p++) writer.Write((byte)0);
            }
        }
        Destroy(image);
    }
    void Require(bool condition, string message)
    {
        if (!condition) { File.WriteAllText(Path.Combine(output, "FAILED.txt"), message); Application.Quit(1); throw new Exception(message); }
        Debug.Log("UI REVIEW PASS: " + message);
    }
}
#endif
