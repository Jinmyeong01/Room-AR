using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

public static class MacDemoBuild
{
    [MenuItem("Room AR/Build macOS demo")]
    public static void Build()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
            throw new BuildFailedException("Play를 종료하고 macOS 데모를 빌드해 주세요.");
        if (!BuildPipeline.IsBuildTargetSupported(BuildTargetGroup.Standalone, BuildTarget.StandaloneOSX))
            throw new BuildFailedException("Unity Hub에서 Mac Build Support를 설치해 주세요.");

        string appRoot = Path.GetDirectoryName(Application.dataPath);
        string destination = Path.Combine(appRoot, "Builds", "Room-AR-Demo.app");
        var args = Environment.GetCommandLineArgs();
        int index = Array.IndexOf(args, "--demo-output");
        if (index >= 0) {
            if (index + 1 >= args.Length || !args[index + 1].EndsWith(".app", StringComparison.OrdinalIgnoreCase))
                throw new BuildFailedException("--demo-output에 .app 파일 경로를 지정해 주세요.");
            destination = Path.GetFullPath(args[index + 1]);
        }
        Directory.CreateDirectory(Path.GetDirectoryName(destination));
        var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions {
            scenes = new[] { "Assets/Prototype.unity" },
            locationPathName = destination,
            target = BuildTarget.StandaloneOSX,
            options = BuildOptions.Development
        });
        if (report.summary.result != BuildResult.Succeeded)
            throw new BuildFailedException($"macOS 데모 빌드 실패 ({report.summary.result}, 오류 {report.summary.totalErrors}개)");
        Debug.Log("Room AR macOS demo: " + destination);
    }
}
