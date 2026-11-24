using System;
using System.IO;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.Scripting;

public partial class RoomPrototype
{
    string pickerToken, pickerProject;
    string PickerDirectory(string token) => Path.Combine(Application.temporaryCachePath, "RoomPlanPicker", token);

    void OpenPlanPicker()
    {
        try {
#if UNITY_EDITOR
            string path = UnityEditor.EditorUtility.OpenFilePanelWithFilters("도면 이미지 선택", "", new[] { "도면 이미지", "png,jpg,jpeg" });
            if (!string.IsNullOrEmpty(path)) ImportPlanImage(path);
#elif UNITY_STANDALONE_OSX
            string path = MacPlanPanel.Choose();
            if (!string.IsNullOrEmpty(path)) ImportPlanImage(path);
#elif UNITY_ANDROID || UNITY_IOS
            if (pickerToken != null) return;
            pickerToken = Guid.NewGuid().ToString("N");
            pickerProject = data.projectId;
            string directory = PickerDirectory(pickerToken);
            Directory.CreateDirectory(directory);
#if UNITY_ANDROID
            using var picker = new AndroidJavaClass("com.roomar.demo.RoomPlanPicker");
            picker.CallStatic("open", gameObject.name, directory, pickerToken);
#else
            RoomARPickPlan(gameObject.name, directory, pickerToken);
#endif
#else
            message = "이 기기에서 샘플 도면을 사용해 주세요.";
#endif
        } catch (Exception ex) {
            if (pickerToken != null) CleanPicker(pickerToken);
            message = "도면 선택기를 열지 못했습니다. " + ex.Message;
        }
    }

    // Android and iOS send an opaque request token and a fixed result name.
    [Preserve] public void ReceivePlanSelection(string reply)
    {
        string[] fields = (reply ?? "").Split('|');
        if (fields.Length != 2 || pickerToken == null || fields[0] != pickerToken) return;
        string token = pickerToken;
        try {
            if (screen != 11 || pickerProject != data.projectId || fields[1] == "cancel") return;
            if (fields[1] != "plan.png" && fields[1] != "plan.jpg") {
                message = "파일을 읽지 못했습니다. 8 MB 이하의 PNG 또는 JPG를 다시 선택해 주세요.";
                return;
            }
            ImportPlanImage(Path.Combine(PickerDirectory(token), fields[1]));
        } finally { CleanPicker(token); }
    }

    void CleanPicker(string token)
    {
        pickerToken = null;
        pickerProject = null;
        try {
            string directory = PickerDirectory(token);
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        } catch (IOException) { }
    }

#if UNITY_IOS && !UNITY_EDITOR
    [DllImport("__Internal")]
    static extern void RoomARPickPlan(string receiver, string directory, string token);
#endif

#if UNITY_STANDALONE_OSX && !UNITY_EDITOR
    static class MacPlanPanel
    {
        const string ObjC = "/usr/lib/libobjc.A.dylib";
        [DllImport(ObjC)] static extern IntPtr objc_getClass(string name);
        [DllImport(ObjC)] static extern IntPtr sel_registerName(string name);
        [DllImport(ObjC, EntryPoint = "objc_msgSend")] static extern IntPtr Send(IntPtr obj, IntPtr sel);
        [DllImport(ObjC, EntryPoint = "objc_msgSend")] static extern void Set(IntPtr obj, IntPtr sel, IntPtr arg);
        [DllImport(ObjC, EntryPoint = "objc_msgSend")] static extern IntPtr StringMessage(IntPtr obj, IntPtr sel, string arg);
        public static string Choose()
        {
            var panel = Send(objc_getClass("NSOpenPanel"), sel_registerName("openPanel"));
            if (panel == IntPtr.Zero) throw new IOException("파일 선택 창을 열 수 없습니다.");
            var types = Send(objc_getClass("NSMutableArray"), sel_registerName("array"));
            foreach (string ext in new[] { "png", "jpg", "jpeg" }) {
                var value = StringMessage(objc_getClass("NSString"), sel_registerName("stringWithUTF8String:"), ext);
                Set(types, sel_registerName("addObject:"), value);
            }
            Set(panel, sel_registerName("setAllowedFileTypes:"), types);
            if (Send(panel, sel_registerName("runModal")).ToInt64() != 1) return null;
            var url = Send(panel, sel_registerName("URL"));
            var path = Send(url, sel_registerName("path"));
            var bytes = Send(path, sel_registerName("UTF8String"));
            return bytes == IntPtr.Zero ? null : Marshal.PtrToStringUTF8(bytes);
        }
    }
#endif
}
