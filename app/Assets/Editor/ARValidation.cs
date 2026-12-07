using System;
using System.IO;
using System.Linq;
using System.Reflection;
using UnityEditor;
using UnityEditor.XR.ARCore;
using UnityEditor.XR.Management;
using UnityEngine;
using UnityEngine.Rendering.Universal;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.ARSubsystems;

public static class ARValidation
{
    public static void BuildAndroid() { Run(); PrototypeBuild.Android(); }
    static void Check(bool ok, string reason) { if (!ok) throw new Exception(reason); Debug.Log("AR CHECK PASS: " + reason); }
    public static void Run()
    {
        ARBuildSetup.Configure();
        var settings = XRGeneralSettingsPerBuildTarget.XRGeneralSettingsForBuildTarget(BuildTargetGroup.Android);
        Check(settings != null && !settings.InitManagerOnStart, "AR does not initialize on launch");
        Check(!settings.Manager.automaticLoading && !settings.Manager.automaticRunning, "XR start is explicit");
        Check(settings.Manager.activeLoaders.Any(l => l.GetType().FullName == "UnityEngine.XR.ARCore.ARCoreLoader"), "ARCore loader included");
        Check(ARCoreSettings.currentSettings.requirement == ARCoreSettings.Requirement.Optional, "AR is optional; 3D remains usable");
        foreach (var guid in AssetDatabase.FindAssets("t:UniversalRendererData", new[] { "Assets" })) {
            var renderer = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(AssetDatabase.GUIDToAssetPath(guid));
            Check(renderer.rendererFeatures.OfType<ARBackgroundRendererFeature>().Any(), renderer.name + " includes camera background rendering");
        }
        Check(RoomARSession.TryAlignment(Vector3.zero, Vector3.forward * 2, out var rotation) && Quaternion.Angle(rotation, Quaternion.identity) < .001f, "Depth wall defines local +Z");
        Check(RoomARSession.TryAlignment(new Vector3(5,0,3), new Vector3(7,0,3), out rotation) && Vector3.Distance(rotation * Vector3.forward, Vector3.right) < .001f, "Rotated wall maps correctly");
        Check(!RoomARSession.TryAlignment(Vector3.zero, Vector3.zero, out _), "Reject coincident points");
        Check(!RoomARSession.TryAlignment(Vector3.zero, new Vector3(0,0,.2f), out _), "Reject short direction baseline");
        Check(!RoomARSession.TryAlignment(Vector3.zero, new Vector3(0,.3f,2), out _), "Reject points on a different height");
        Check(!RoomARSession.TryAlignment(Vector3.zero, new Vector3(float.NaN,0,2), out _), "Reject invalid coordinates");
        Check(RoomARSession.AcceptLayoutFloor(PlaneClassifications.Floor, .02f, 1.4f, 0f), "Detected floor near the confirmed floor height");
        Check(RoomARSession.AcceptLayoutFloor(PlaneClassifications.None, 0f, 1.4f, 0f), "Visible unclassified floor can be confirmed");
        Check(!RoomARSession.AcceptLayoutFloor(PlaneClassifications.None, .55f, 1.4f, 0f), "Raised mattress cannot replace an observed or confirmed floor");
        Check(!RoomARSession.AcceptLayoutFloor(PlaneClassifications.Table, .03f, 1.4f, 0f), "Table surface never becomes the layout floor");
        Check(!RoomARSession.AcceptLayoutFloor(PlaneClassifications.None, 0f, 1.4f, null), "No tracked floor level requires another scan");
        var obj = new GameObject("AR Validation Temporary");
        try {
            var controller = obj.AddComponent<RoomARSession>();
            var app = obj.AddComponent<RoomPrototype>();
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            typeof(RoomPrototype).GetField("ar", flags).SetValue(app, controller);
            var data = (RoomData)typeof(RoomPrototype).GetField("data", flags).GetValue(app);
            var before = JsonUtility.ToJson(data);
            Check(!controller.CanEdit && !controller.Live, "No edits without a tracked aligned session");
            typeof(RoomPrototype).GetMethod("SaveARResult", flags).Invoke(app, null);
            Check(before == JsonUtility.ToJson(data), "Untracked confirmation cannot modify revisions or data");
            var rotated = new GameObject("Rotated Furniture");
            rotated.transform.SetParent(obj.transform, false);
            rotated.transform.rotation = Quaternion.Euler(0, 73, 0);
            typeof(RoomPrototype).GetMethod("Cube", flags).Invoke(app, new object[] { rotated.transform, Vector3.zero, new Vector3(2, .1f, 1), Color.white, false });
            Check(Quaternion.Angle(rotated.transform.GetChild(0).rotation, rotated.transform.rotation) < .001f, "Furniture parts inherit room and furniture rotation");
        } finally { UnityEngine.Object.DestroyImmediate(obj); }
        Directory.CreateDirectory("UIReview");
        File.WriteAllText("UIReview/ar-validation.txt", "PASS: explicit XR startup; optional ARCore; camera renderer features; valid/invalid alignment geometry; untracked edit/confirmation guard; furniture part rotation.\nPhysical camera, plane tracking, anchor stability and pause/resume must be tested on a supported Android device.");
    }
}

