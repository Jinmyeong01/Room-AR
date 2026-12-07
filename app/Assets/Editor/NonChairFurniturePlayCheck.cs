using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UIElements;

public static partial class LightweightMeshPlayCheck
{
    static IEnumerator ChooseCatalogFurniture(CatalogItem product)
    {
        if (Get<int>("screen") == 4) { Press("추가"); yield return Wait(); }
        Press("제품 목록"); yield return Wait();
        Press(product.type); yield return Wait();
        int before = Data.furniture.Count;
        Press(Row(product.name)); yield return Wait();
        if (Data.furniture.Count == before + 1) {
            OpenEditorAfterCatalogChoice(); yield return Wait();
        }
    }

    static IEnumerator CheckNonChairCatalog()
    {
        var categories = new[] { "책상", "침대", "옷장" };
        var catalog = categories.Select(category => Products
            .Where(p => p.type == category && p.HasVisualMesh && !string.IsNullOrEmpty(p.source))
            .OrderBy(p => p.id, StringComparer.Ordinal).ToArray()).ToArray();
        Require(catalog.All(group => group.Length == 3), "Three individual desk, bed and wardrobe meshes per category");
        var obscured = new List<string>();
        foreach (bool analyzed in new[] { false, true }) {
            foreach (var group in catalog) {
                var pieces = group.Concat(new[] { group[0] }).ToArray();
                string category = group[0].id.Split('-')[0].ToLowerInvariant();
                yield return CheckCatalogFurnitureLayout(analyzed, category, pieces, obscured);
            }
            yield return CheckCatalogFurnitureLayout(analyzed, "mixed", catalog.Select(group => group[0]).ToArray(), obscured);
        }

        yield return CheckCompactBedLayout(catalog[1], obscured);

        // This room is narrower than a wardrobe and shorter than a bed. A one-metre
        // desk does fit once, leaving too little space for another desk of that size.
        yield return StartCatalogTestRoom(false, "가구 공간 부족 점검", 1, 1);
        var desk = catalog[0][0];
        yield return ChooseCatalogFurniture(desk);
        CheckPlaced(desk, 1, "One small desk fits in the measured room");
        string occupied = JsonUtility.ToJson(Data);
        foreach (var product in new[] { desk, catalog[1][0], catalog[2][0] }) {
            yield return ChooseCatalogFurniture(product);
            CheckRefusedFurniture(product, occupied);
        }
        Require(obscured.Count == 0, "Each added non-chair instance is visible in the default 3D view: " + string.Join(", ", obscured));
    }

    static void CheckRefusedFurniture(CatalogItem product, string original)
    {
        var notice = Get<Label>("notice");
        Require(Get<int>("screen") == 3 && JsonUtility.ToJson(Data) == original && notice != null &&
            notice.resolvedStyle.display != DisplayStyle.None && notice.text.Contains("빈자리"),
            "Insufficient space leaves existing furniture intact and visibly explains the refusal: " + product.id);
    }

    static IEnumerator CheckCompactBedLayout(CatalogItem[] beds, List<string> obscured)
    {
        yield return StartCatalogTestRoom(false, "침대 네 개 6×5 m 점검", 6, 5);
        for (int i = 0; i < beds.Length; i++) {
            yield return ChooseCatalogFurniture(beds[i]);
            CheckPlaced(beds[i], i + 1, "6×5 m bedroom");
        }
        string original = JsonUtility.ToJson(Data);
        yield return ChooseCatalogFurniture(beds[0]);
        var placed = beds;
        if (Get<int>("screen") == 3) {
            CheckRefusedFurniture(beds[0], original);
            yield return Shot("furniture-manual-6x5-bed-refusal");
            Press("배치 편집으로"); yield return Wait();
        } else {
            CheckPlaced(beds[0], beds.Length + 1, "Fourth bed fits next to the unchanged neighbors");
            placed = beds.Concat(new[] { beds[0] }).ToArray();
        }
        yield return CheckRenderedFurniture(placed, "furniture-manual-6x5-bed", obscured);
        yield return Shot("furniture-manual-6x5-bed");
    }

    static IEnumerator CheckCatalogFurnitureLayout(bool analyzed, string scenario, CatalogItem[] products, List<string> obscured)
    {
        yield return StartCatalogTestRoom(analyzed, "가구 표시 점검 " + scenario, analyzed ? 20 : 8, 7);
        string title = Data.name;
        for (int i = 0; i < products.Length; i++) {
            yield return ChooseCatalogFurniture(products[i]);
            CheckPlaced(products[i], i + 1, "Catalog " + scenario);
        }
        Require(Data.furniture.Select(f => f.id).Distinct().Count() == products.Length,
            "Every catalog addition creates a separate instance even when the SKU repeats");
        string stage = $"furniture-{Data.roomInput}-{scenario}";
        int before = obscured.Count;
        yield return CheckRenderedFurniture(products, stage, obscured);
        yield return Shot(stage);

        // An opposite, elevated camera angle distinguishes genuine occlusion in
        // the initial view from a missing instance. Keep the initial evidence.
        if (obscured.Count > before) {
            Press("보기 옵션"); yield return Wait();
            Press(Root.Q<Button>("room-orbit-toggle")); yield return Wait();
            var bounds = Preview.worldBound;
            var from = new Vector2(bounds.xMin + bounds.width * .15f, bounds.yMin + bounds.height * .15f);
            var to = from + new Vector2(bounds.width * .48f, bounds.height * .45f);
            Pointer(EventType.MouseDown, from); Pointer(EventType.MouseDrag, to); Pointer(EventType.MouseUp, to);
            yield return Wait();
            yield return CheckRenderedFurniture(products, stage + "-orbited", null);
            yield return Shot(stage + "-orbited");
            Press("전체 보기"); yield return Wait();
        }
        Press("기기에 저장"); yield return Wait();
        string saved = JsonUtility.ToJson(Data);
        Press("목록"); yield return Wait();
        Press(Row(title)); yield return Wait();
        Require(JsonUtility.ToJson(Data) == saved, stage + " keeps every instance, size and pose after reopening");
        yield return CheckRenderedFurniture(products, stage + "-reopened", obscured);
    }
}
