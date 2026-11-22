using System;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEditor.XR.ARKit;
using UnityEditor.XR.Management;
using UnityEditor.XR.Management.Metadata;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.XR.Management;

public static class AppleBuild
{
    [MenuItem("Room Prototype/Configure iPhone and iPad")]
    public static void Configure()
    {
        ARBuildSetup.Configure(); // Retain shared camera renderer features and Android settings.
        EditorBuildSettings.TryGetConfigObject(XRGeneralSettings.k_SettingsKey, out XRGeneralSettingsPerBuildTarget per);
        var group = BuildTargetGroup.iOS;
        if (!per.HasSettingsForBuildTarget(group)) per.CreateDefaultSettingsForBuildTarget(group);
        if (!per.HasManagerSettingsForBuildTarget(group)) per.CreateDefaultManagerSettingsForBuildTarget(group);
        var general = per.SettingsForBuildTarget(group);
        general.InitManagerOnStart = false;
        general.Manager.automaticLoading = false;
        general.Manager.automaticRunning = false;
        if (!XRPackageMetadataStore.AssignLoader(general.Manager, "UnityEngine.XR.ARKit.ARKitLoader", group))
            throw new Exception("Unable to assign ARKit loader. Install iOS Build Support for this Unity Editor.");
        EditorUtility.SetDirty(general); EditorUtility.SetDirty(general.Manager); EditorUtility.SetDirty(per);
        var kit = ARKitSettings.currentSettings;
        if (kit == null) {
            kit = ScriptableObject.CreateInstance<ARKitSettings>();
            AssetDatabase.CreateAsset(kit, "Assets/XR/ARKitSettings.asset");
            ARKitSettings.currentSettings = kit;
        }
        kit.requirement = ARKitSettings.Requirement.Optional;
        kit.faceTracking = false;
        EditorUtility.SetDirty(kit);
        PlayerSettings.SetApplicationIdentifier(group, "com.arteam.roomprototype");
        PlayerSettings.SetScriptingBackend(NamedBuildTarget.iOS, ScriptingImplementation.IL2CPP);
        PlayerSettings.SetArchitecture(NamedBuildTarget.iOS, 1);
        PlayerSettings.iOS.targetOSVersionString = "15.0";
        PlayerSettings.iOS.targetDevice = iOSTargetDevice.iPhoneAndiPad;
        PlayerSettings.iOS.sdkVersion = iOSSdkVersion.DeviceSDK;
        PlayerSettings.iOS.cameraUsageDescription = "실제 방의 바닥을 인식하고 입력한 가구 배치를 AR로 확인하기 위해 카메라를 사용합니다.";
        PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.iOS, false);
        PlayerSettings.SetGraphicsAPIs(BuildTarget.iOS, new[] { GraphicsDeviceType.Metal });
        AssetDatabase.SaveAssets();
        if (general.InitManagerOnStart || !general.Manager.activeLoaders.Any(x => x.GetType().FullName == "UnityEngine.XR.ARKit.ARKitLoader"))
            throw new Exception("ARKit startup validation failed");
        Debug.Log("APPLE CHECK PASS: ARKit loader, explicit startup, optional AR, camera usage, iPhone+iPad, Metal, ARM64.");
    }

    [MenuItem("Room Prototype/Build iOS Xcode Project")]
    public static void Export()
    {
        if (!BuildPipeline.IsBuildTargetSupported(BuildTargetGroup.iOS, BuildTarget.iOS))
            throw new Exception("Install Unity 6000.3.19f1 iOS Build Support first.");
        Configure(); UIAssets.Prepare();
        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene);
        EditorSceneManager.SaveScene(scene, "Assets/Prototype.unity");
        PlayerSettings.companyName = "AR Team";
        PlayerSettings.productName = "Room AR Prototype";
        PlayerSettings.bundleVersion = "0.3.1";
        PlayerSettings.iOS.buildNumber = "3";
        PlayerSettings.defaultInterfaceOrientation = UIOrientation.Portrait;
        var report = BuildPipeline.BuildPlayer(new[] { "Assets/Prototype.unity" }, "Builds/iOS-0.3.1", BuildTarget.iOS, BuildOptions.Development);
        if (report.summary.result != BuildResult.Succeeded) throw new Exception("iOS export failed: " + report.summary.result);
    }
}

