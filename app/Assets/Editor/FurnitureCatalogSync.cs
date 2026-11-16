#if UNITY_EDITOR
using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

[InitializeOnLoad]
public sealed class FurnitureCatalogSync : IPreprocessBuildWithReport
{
    const string DestinationAsset = "Assets/Resources/furniture_database.json";

    static FurnitureCatalogSync()
    {
        EditorApplication.delayCall += () => Sync(false);
    }

    public int callbackOrder => 0;

    public void OnPreprocessBuild(BuildReport report)
    {
        Sync(true);
    }

    [MenuItem("Room AR/Sync Furniture Catalog")]
    static void SyncFromMenu()
    {
        Sync(true);
    }

    static void Sync(bool failWhenMissing)
    {
        var appRoot = Directory.GetParent(Application.dataPath)?.FullName;
        var repositoryRoot = appRoot == null ? null : Directory.GetParent(appRoot)?.FullName;
        var sourcePath = repositoryRoot == null
            ? null
            : Path.Combine(repositoryRoot, "data", "furniture_database.json");
        var destinationPath = Path.Combine(Application.dataPath, "Resources", "furniture_database.json");

        if (sourcePath == null || !File.Exists(sourcePath))
        {
            var message = "Canonical furniture catalog was not found at data/furniture_database.json.";
            if (failWhenMissing) throw new FileNotFoundException(message, sourcePath);
            Debug.LogError(message);
            return;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(destinationPath) ?? Application.dataPath);
        var sourceText = File.ReadAllText(sourcePath);
        var destinationText = File.Exists(destinationPath) ? File.ReadAllText(destinationPath) : null;
        if (string.Equals(sourceText, destinationText, StringComparison.Ordinal)) return;

        File.WriteAllText(destinationPath, sourceText);
        AssetDatabase.ImportAsset(DestinationAsset, ImportAssetOptions.ForceUpdate);
        Debug.Log("Synced Unity furniture catalog from data/furniture_database.json.");
    }
}
#endif
