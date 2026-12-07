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
        foreach (string file in new[] { "phone_ar.py", "phone_layout.py", "phone_materials.py", "phone_qr.py", "quicklook.py", "rmv1.py", "android_ar.html", "floor-card.html", "floor-card.png" }) {
            string source = Path.Combine(folder, file);
            if (!File.Exists(source)) throw new BuildFailedException("휴대폰 AR 빌드 입력이 없습니다: " + source);
            context.AddAdditionalPathToStreamingAssets(source, "PhoneAR/" + file);
        }
        context.AddAdditionalPathToStreamingAssets(Path.Combine(Application.dataPath, "Resources/FurnitureAppearances.json"), "PhoneAR/FurnitureAppearances.json");
        foreach (string file in new[] { "desktop_registry.py", "registry.py", "registry_store.py", "demo_mesh.py",
                                       "seller_source.py", "seller_web.py", "seller_inquiries.py", "seller.html", "buyer.html", "roles.html", "floorplan_service.py",
                                       "buyer_models.py", "buyer_photo.html", "mesh-preview.js", "developer.html", "open_developer.py", "campus_desktop.py",
                                       "trellis_jobs.py", "trellis_backend.py", "seller_worker.py", "prepare_trellis_mesh.py", "photo_to_3d.py" }) {
            context.AddAdditionalPathToStreamingAssets(Path.Combine(folder, file), "PhoneAR/" + file);
        }
        foreach (string file in Directory.GetFiles(Path.Combine(folder, "demo_assets"))) {
            string name = Path.GetFileName(file);
            if (name == "products.json" || name.EndsWith(".bytes", StringComparison.Ordinal))
                context.AddAdditionalPathToStreamingAssets(file, "PhoneAR/demo_assets/" + name);
        }
        foreach (string file in new[] { "Room-AR-Camera-Demo.apk", "Room-AR-Android.apk" }) {
            string companion = Path.Combine(folder, file);
            if (File.Exists(companion)) context.AddAdditionalPathToStreamingAssets(companion, "PhoneAR/" + file);
        }
    }
}
