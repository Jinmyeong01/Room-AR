using System.Linq;
using System.Xml;
using UnityEditor;
#if UNITY_ANDROID
using UnityEditor.Android;
#endif
using UnityEditor.XR.ARCore;
using UnityEditor.XR.Management;
using UnityEditor.XR.Management.Metadata;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.Management;

public static class ARBuildSetup
{
    public static void Configure()
    {
        PlayerSettings.defaultInterfaceOrientation = UIOrientation.AutoRotation;
        PlayerSettings.allowedAutorotateToPortrait = true;
        PlayerSettings.allowedAutorotateToLandscapeLeft = true;
        PlayerSettings.allowedAutorotateToLandscapeRight = true;
        if (!AssetDatabase.IsValidFolder("Assets/XR")) AssetDatabase.CreateFolder("Assets", "XR");
        if (!EditorBuildSettings.TryGetConfigObject(XRGeneralSettings.k_SettingsKey, out XRGeneralSettingsPerBuildTarget per)) {
            per = ScriptableObject.CreateInstance<XRGeneralSettingsPerBuildTarget>();
            AssetDatabase.CreateAsset(per, "Assets/XR/GeneralSettings.asset");
            EditorBuildSettings.AddConfigObject(XRGeneralSettings.k_SettingsKey, per, true);
        }
        if (!per.HasSettingsForBuildTarget(BuildTargetGroup.Android)) per.CreateDefaultSettingsForBuildTarget(BuildTargetGroup.Android);
        if (!per.HasManagerSettingsForBuildTarget(BuildTargetGroup.Android)) per.CreateDefaultManagerSettingsForBuildTarget(BuildTargetGroup.Android);
        var general = per.SettingsForBuildTarget(BuildTargetGroup.Android);
        general.InitManagerOnStart = false;
        general.Manager.automaticLoading = false; general.Manager.automaticRunning = false;
        if (!XRPackageMetadataStore.AssignLoader(general.Manager, "UnityEngine.XR.ARCore.ARCoreLoader", BuildTargetGroup.Android)) throw new System.Exception("Cannot assign ARCore loader");
        EditorUtility.SetDirty(general); EditorUtility.SetDirty(general.Manager); EditorUtility.SetDirty(per);
        var core = ARCoreSettings.currentSettings;
        if (core == null) { core = ScriptableObject.CreateInstance<ARCoreSettings>(); AssetDatabase.CreateAsset(core, "Assets/XR/ARCoreSettings.asset"); ARCoreSettings.currentSettings = core; }
        core.requirement = ARCoreSettings.Requirement.Optional; core.depth = ARCoreSettings.Requirement.Optional;
        EditorUtility.SetDirty(core);
        foreach (var guid in AssetDatabase.FindAssets("t:UniversalRendererData", new[] { "Assets" })) {
            var renderer = AssetDatabase.LoadAssetAtPath<UniversalRendererData>(AssetDatabase.GUIDToAssetPath(guid));
            if (renderer.rendererFeatures.OfType<ARBackgroundRendererFeature>().Any()) continue;
            var feature = ScriptableObject.CreateInstance<ARBackgroundRendererFeature>(); feature.name = "AR Camera Background";
            AssetDatabase.AddObjectToAsset(feature, renderer); renderer.rendererFeatures.Add(feature);
            renderer.SetDirty(); EditorUtility.SetDirty(renderer);
        }
        if (AssetDatabase.LoadAssetAtPath<Material>("Assets/Resources/ARGuideMaterial.mat") == null) {
            var mat = new Material(Shader.Find("Universal Render Pipeline/Unlit")); mat.color = new Color(.95f,.70f,.24f);
            AssetDatabase.CreateAsset(mat, "Assets/Resources/ARGuideMaterial.mat");
        }
        PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.Android, false);
        PlayerSettings.SetGraphicsAPIs(BuildTarget.Android, new[] { GraphicsDeviceType.OpenGLES3 });
        AssetDatabase.SaveAssets();
    }
}
#if UNITY_ANDROID
public class ARPermissionManifest : IPostGenerateGradleAndroidProject
{
    public int callbackOrder => 1000;
    public void OnPostGenerateGradleAndroidProject(string path)
    {
        var file = System.IO.Path.Combine(path, "src/main/AndroidManifest.xml");
        var doc = new XmlDocument(); doc.Load(file);
        var app = doc.SelectSingleNode("/manifest/application");
        const string ns = "http://schemas.android.com/apk/res/android";
        var entry = app.ChildNodes.Cast<XmlNode>().OfType<XmlElement>().FirstOrDefault(x => x.Name == "meta-data" && x.GetAttribute("name", ns) == "unityplayer.SkipPermissionsDialog");
        if (entry == null) { entry = doc.CreateElement("meta-data"); app.AppendChild(entry); }
        entry.SetAttribute("name", ns, "unityplayer.SkipPermissionsDialog"); entry.SetAttribute("value", ns, "true"); doc.Save(file);
    }
}
#endif
