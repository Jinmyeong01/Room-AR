using System;
using System.Collections.Generic;
using UnityEngine;

// Palette entries are sRGB swatches. FaceMaterials uses the exact RMV1 face order.
[Serializable]
public sealed class FurnitureAppearance
{
    public string id, meshSha256, option;
    [SerializeField] string[] palette;
    [SerializeField] string faceMaterials;
    [SerializeField] int triangleCount;

    public Color32[] Colors { get; private set; }
    public byte[] FaceMaterials { get; private set; }

    [Serializable] sealed class Manifest { public FurnitureAppearance[] items = null; }
    static Dictionary<string, FurnitureAppearance> byHash;

    public static FurnitureAppearance ForMesh(string meshSha256)
    {
        if (string.IsNullOrEmpty(meshSha256)) return null;
        if (byHash == null) {
            byHash = new Dictionary<string, FurnitureAppearance>(StringComparer.Ordinal);
            var asset = Resources.Load<TextAsset>("FurnitureAppearances");
            if (asset != null) {
                var entries = JsonUtility.FromJson<Manifest>(asset.text)?.items;
                if (entries != null) {
                    foreach (var entry in entries) {
                        if (entry != null && entry.Decode()) byHash[entry.meshSha256] = entry;
                    }
                }
            }
        }
        return byHash.TryGetValue(meshSha256, out var appearance) ? appearance : null;
    }

    bool Decode()
    {
        if (!RegistryMeshCache.ValidHash(meshSha256) || triangleCount <= 0 ||
            palette == null || palette.Length == 0 || palette.Length > 256) return false;
        Colors = new Color32[palette.Length];
        for (int i = 0; i < palette.Length; i++) {
            string swatch = palette[i];
            if (swatch == null || swatch.Length != 7 || swatch[0] != '#' ||
                !ColorUtility.TryParseHtmlString(swatch, out var color)) return false;
            Colors[i] = color;
        }
        if (string.IsNullOrEmpty(faceMaterials)) return Colors.Length == 1;
        try { FaceMaterials = Convert.FromBase64String(faceMaterials); }
        catch (FormatException) { return false; }
        return FaceMaterials.Length == triangleCount && Array.TrueForAll(FaceMaterials, slot => slot < Colors.Length);
    }
}
