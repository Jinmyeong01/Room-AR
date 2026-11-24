using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEngine;

public sealed class PhoneARBuild : BuildPlayerProcessor
{
    public override void PrepareForBuild(BuildPlayerContext context)
    {
        if (context.BuildPlayerOptions.target != BuildTarget.StandaloneOSX) return;
        string folder = Environment.GetEnvironmentVariable("ROOM_AR_PHONE_RESOURCES");
        if (string.IsNullOrEmpty(folder))
            folder = Path.GetFullPath(Path.Combine(Application.dataPath, "../../server"));
        foreach (string file in new[] { "phone_ar.py", "phone_qr.py", "quicklook.py", "rmv1.py", "android_ar.html" }) {
            string source = Path.Combine(folder, file);
            if (!File.Exists(source)) throw new BuildFailedException("휴대폰 AR 빌드 입력이 없습니다: " + source);
            context.AddAdditionalPathToStreamingAssets(source, "PhoneAR/" + file);
        }
        string companion = Path.Combine(folder, "Room-AR-Android.apk");
        if (File.Exists(companion))
            context.AddAdditionalPathToStreamingAssets(companion, "PhoneAR/Room-AR-Android.apk");
    }
}
