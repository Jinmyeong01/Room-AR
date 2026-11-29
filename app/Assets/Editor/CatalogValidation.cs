using System;
using System.Linq;
using UnityEngine;

public static class CatalogValidation
{
    public static void Android() { Verify(); ARValidation.BuildAndroid(); }
    public static void IOS() { Verify(); AppleBuild.Export(); }
    static void Verify()
    {
        var items = JsonUtility.FromJson<CatalogList>(Resources.Load<TextAsset>("FurnitureCatalog").text).products;
        if (items.Select(p => p.id).Distinct().Count() != items.Length ||
            new[] { "의자", "책상", "침대", "옷장" }.Any(kind => items.Count(p => p.HasVisualMesh && p.type == kind) < 15) ||
            items.Count(p => p.group == "Type A") != 4 || items.Count(p => p.group == "Type B") != 4)
            throw new Exception("Unexpected catalog IDs or dataset split");
        foreach (var item in items) {
            var stored = JsonUtility.FromJson<FurnitureData>(JsonUtility.ToJson(item.Place()));
            if (stored.catalogId != item.id || Mathf.Abs(1000 * stored.w - item.widthMm) > .01f ||
                Mathf.Abs(1000 * stored.d - item.depthMm) > .01f || Mathf.Abs(1000 * stored.h - item.PlacementHeightMm) > .01f ||
                !FurniturePart.Shape(stored).Any())
                throw new Exception("Invalid placement or persistence: " + item.id);
        }
        if (items.Single(p => p.id == "ohou-1858821").widthMm != 1020 ||
            items.Single(p => p.id == "ikea-30492671").heightMm != 860 ||
            items.Single(p => p.id == "ohou-833217").heightMm != 740 ||
            !FurniturePart.Shape(new FurnitureData()).Any())
            throw new Exception("Frame dimensions, wardrobe width or legacy furniture failed");
        Debug.Log("CATALOG PASS: IDs, dataset split, dimensions, save roundtrip and shared geometry.");
        VisualMeshValidation.Run();
    }
}
