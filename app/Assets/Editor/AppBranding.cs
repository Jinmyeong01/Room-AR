using System;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

public sealed class AppBranding : IPreprocessBuildWithReport
{
    public int callbackOrder => -10;
    public void OnPreprocessBuild(BuildReport report) => Configure();

    public static void Configure()
    {
        const string folder = "Assets/Branding/";
        var icon = AssetDatabase.LoadAssetAtPath<Texture2D>(folder + "AppIcon.png");
        var foreground = AssetDatabase.LoadAssetAtPath<Texture2D>(folder + "AdaptiveForeground.png");
        var background = AssetDatabase.LoadAssetAtPath<Texture2D>(folder + "AdaptiveBackground.png");
        if (icon == null || foreground == null || background == null) throw new Exception("Branding images missing");
        var importer = (TextureImporter)AssetImporter.GetAtPath(folder + "SplashLogo.png");
        if (importer.textureType != TextureImporterType.Sprite) {
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.mipmapEnabled = false;
            importer.alphaIsTransparency = true;
            importer.SaveAndReimport();
        }
        PlayerSettings.SetIconsForTargetGroup(BuildTargetGroup.Unknown, new[] { icon });
        foreach (var target in new[] { NamedBuildTarget.Android, NamedBuildTarget.iOS }) {
            foreach (var kind in PlayerSettings.GetSupportedIconKinds(target)) {
                var slots = PlayerSettings.GetPlatformIcons(target, kind);
                foreach (var slot in slots) {
                    var layers = new Texture2D[slot.maxLayerCount];
                    if (layers.Length > 1) {
                        layers[0] = background;
                        for (int i = 1; i < layers.Length; i++) layers[i] = foreground;
                    } else layers[0] = icon;
                    slot.SetTextures(layers);
                }
                PlayerSettings.SetPlatformIcons(target, kind, slots);
            }
        }
        PlayerSettings.SplashScreen.show = true;
        PlayerSettings.SplashScreen.showUnityLogo = false;
        PlayerSettings.SplashScreen.animationMode = PlayerSettings.SplashScreen.AnimationMode.Static;
        PlayerSettings.SplashScreen.backgroundColor = new Color(252/255f, 252/255f, 250/255f);
        PlayerSettings.SplashScreen.overlayOpacity = 0;
        PlayerSettings.SplashScreen.logos = new[] {
            PlayerSettings.SplashScreenLogo.Create(2f, AssetDatabase.LoadAssetAtPath<Sprite>(folder + "SplashLogo.png"))
        };
        PlayerSettings.iOS.SetiPhoneLaunchScreenType(iOSLaunchScreenType.ImageAndBackgroundConstant);
        PlayerSettings.iOS.SetiPadLaunchScreenType(iOSLaunchScreenType.ImageAndBackgroundConstant);
        var launch = AssetDatabase.LoadAssetAtPath<Texture2D>(folder + "LaunchIcon.png");
        foreach (iOSLaunchScreenImageType kind in Enum.GetValues(typeof(iOSLaunchScreenImageType)))
            PlayerSettings.iOS.SetLaunchScreenImage(launch, kind);
        AssetDatabase.SaveAssets();
        if (PlayerSettings.SplashScreen.showUnityLogo || PlayerSettings.SplashScreen.logos.Length != 1)
            throw new Exception("Icon-only startup configuration failed");
        Debug.Log("BRANDING PASS: custom app icons and single static splash logo.");
    }
}
