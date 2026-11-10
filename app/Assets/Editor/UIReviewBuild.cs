using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
public static class UIReviewBuild
{
    public static void Windows()
    {
        UIAssets.Prepare();
        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene);
        EditorSceneManager.SaveScene(scene, "Assets/Prototype.unity");
        var name = PlayerSettings.productName;
        var width = PlayerSettings.defaultScreenWidth;
        var height = PlayerSettings.defaultScreenHeight;
        var mode = PlayerSettings.fullScreenMode;
        try {
            PlayerSettings.productName = "Room UI Review";
            PlayerSettings.defaultScreenWidth = 420;
            PlayerSettings.defaultScreenHeight = 900;
            PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
            var r = BuildPipeline.BuildPlayer(new[] { "Assets/Prototype.unity" }, "Builds/UIReview/RoomUIReview.exe", BuildTarget.StandaloneWindows64, BuildOptions.Development);
            if (r.summary.result != UnityEditor.Build.Reporting.BuildResult.Succeeded) throw new System.Exception("UI review build failed");
        } finally {
            PlayerSettings.productName = name; PlayerSettings.defaultScreenWidth = width; PlayerSettings.defaultScreenHeight = height; PlayerSettings.fullScreenMode = mode;
        }
    }
}
