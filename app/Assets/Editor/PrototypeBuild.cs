using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
public static class PrototypeBuild {
 public static void Android(){ARBuildSetup.Configure();UIAssets.Prepare();var scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene);EditorSceneManager.SaveScene(scene,"Assets/Prototype.unity");PlayerSettings.companyName="AR Team";PlayerSettings.productName="Room AR Prototype";PlayerSettings.bundleVersion="0.3.2";PlayerSettings.Android.bundleVersionCode=6;PlayerSettings.SetApplicationIdentifier(BuildTargetGroup.Android,"com.arteam.roomprototype");PlayerSettings.Android.minSdkVersion=AndroidSdkVersions.AndroidApiLevel29;PlayerSettings.Android.targetSdkVersion=AndroidSdkVersions.AndroidApiLevel35;PlayerSettings.SetScriptingBackend(UnityEditor.Build.NamedBuildTarget.Android,ScriptingImplementation.IL2CPP);PlayerSettings.Android.targetArchitectures=AndroidArchitecture.ARM64;PlayerSettings.defaultInterfaceOrientation=UIOrientation.Portrait;System.IO.Directory.CreateDirectory("Builds");var r=BuildPipeline.BuildPlayer(new[]{"Assets/Prototype.unity"},"Builds/RoomPrototype-0.3.2.apk",BuildTarget.Android,BuildOptions.Development);if(r.summary.result!=UnityEditor.Build.Reporting.BuildResult.Succeeded)throw new System.Exception("Build failed: "+r.summary.result);}
}


