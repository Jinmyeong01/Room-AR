using System;
using System.Collections;
using System.Linq;
using UnityEngine;
using UnityEngine.UIElements;

public static partial class LightweightMeshPlayCheck
{
    static IEnumerator CheckFurnitureSelectionAppearance()
    {
        CheckCatalogFinishes();
        yield return CheckRoomFinishes(new[] { "CHAIR-003", "DESK-001", "BED-003", "WARDROBE-001" },
            "representative-four-finishes", "furniture-selection-outline");
        yield return CheckRoomFinishes(new[] { "CHAIR-004", "DESIGN-DESK-02", "DESIGN-BED-07", "WARDROBE-003" },
            "expanded-catalog-finishes", "expanded-catalog-selection");
    }

    static void CheckCatalogFinishes()
    {
        var root = new GameObject("Catalog finish verification");
        root.SetActive(false);
        var surface = Resources.Load<Material>("FurnitureMaterial");
        try {
            foreach (var product in Products.Where(p => p.HasVisualMesh)) {
                var finish = FurnitureAppearance.ForMesh(product.visualMeshSha256);
                Require(finish != null && finish.id == product.id, product.id + " loads its source palette");
                var model = new GameObject(product.id);
                model.transform.SetParent(root.transform, false);
                if (!FurnitureVisualMeshes.TryAttach(model.transform, product.Place(), product, surface, Color.magenta, out var error))
                    throw new InvalidOperationException(product.id + ": " + error);
                var mesh = model.GetComponentInChildren<MeshFilter>(true).sharedMesh;
                var materials = model.GetComponentInChildren<MeshRenderer>(true).sharedMaterials;
                var source = VisualMeshBinary.Read(FurnitureVisualMeshes.ReadSource(product));
                var offsets = new int[materials.Length];
                var groups = Enumerable.Range(0, mesh.subMeshCount).Select(mesh.GetTriangles).ToArray();
                Require(materials.Select(m => (Color32)m.GetColor("_BaseColor")).SequenceEqual(finish.Colors) &&
                    groups.Length == finish.Colors.Length, product.id + " attaches every source swatch");
                for (int start = 0; start < source.Indices.Length; start += 3) {
                    int slot = finish.FaceMaterials?[start / 3] ?? 0;
                    for (int corner = 0; corner < 3; corner++) {
                        if (groups[slot][offsets[slot]++] != source.Indices[start + corner])
                            throw new InvalidOperationException(product.id + ": surface differs at face " + start/3);
                    }
                }
                Require(groups.Select(g => g.Length).SequenceEqual(offsets), product.id + " retains every original material face");
            }
        } finally { UnityEngine.Object.Destroy(root); }
    }

    static IEnumerator CheckRoomFinishes(string[] ids, string roomShot, string selectedShot)
    {
        yield return StartCatalogTestRoom(false, "가구 옵션 색상", 5, 4.5f);
        var points = new[] { new Vector2(3.9f, .85f), new Vector2(2.3f, 1.05f),
            new Vector2(1.1f, 2.55f), new Vector2(3.8f, 3.5f) };
        for (int i = 0; i < ids.Length; i++) {
            var product = Product(ids[i]);
            Press("추가"); yield return Wait();
            Press(product.type); yield return Wait();
            Press(Root.Q<Button>("choose-" + product.id)); yield return Wait();
            OpenEditorAfterCatalogChoice(); yield return Wait();
            var item = Data.furniture.Last();
            var model = Invoke<Transform>("ModelFor", item);
            Invoke<object>("ApplyFurniturePose", item, model, points[i].x, points[i].y, 0f);
            var finish = FurnitureAppearance.ForMesh(product.visualMeshSha256);
            var source = VisualMeshBinary.Read(FurnitureVisualMeshes.ReadSource(product));
            var filter = model.GetComponentInChildren<MeshFilter>();
            var mesh = filter.sharedMesh;
            var materials = filter.GetComponent<Renderer>().sharedMaterials;
            Require(item.catalogId == product.id && finish != null && finish.Colors.Length == mesh.subMeshCount &&
                materials.Select(m => (Color32)m.GetColor("_BaseColor")).SequenceEqual(finish.Colors) &&
                Vector2.Distance(new Vector2(item.x, item.z), points[i]) < .001f,
                product.id + " uses its registered finish on the placed metric model");
            for (int slot = 0; slot < finish.Colors.Length; slot++) {
                var expectedIndices = source.Indices.Where((_, k) => (finish.FaceMaterials?[k / 3] ?? 0) == slot);
                Require(mesh.GetTriangles(slot).SequenceEqual(expectedIndices),
                    product.id + " maps original triangles to finish slot " + slot);
            }
        }
#if UNITY_EDITOR_OSX
        CheckPhoneLayoutGeometry();
#endif
        yield return Shot(roomShot);
        var camera = Get<Camera>("cam");
        var target = camera.targetTexture;
        var buffer = new Texture2D(target.width, target.height, TextureFormat.RGBA32, false);
        try {
            for (int i = 0; i < ids.Length; i++) {
                var item = Data.furniture[i];
                var alternate = Data.furniture[(i+1) % ids.Length];
                Press(Root.Q<Button>("placed-" + alternate.id)); yield return Wait();
                var baseline = ReadFurnitureView(target, buffer);
                var model = Invoke<Transform>("ModelFor", item);
                var renderer = model.GetComponentInChildren<MeshRenderer>();
                var old = new MaterialPropertyBlock();
                renderer.GetPropertyBlock(old);
                Color32[] marked;
                try {
                    FurnitureVisualMeshes.SetTint(renderer, Color.magenta);
                    yield return Wait();
                    marked = ReadFurnitureView(target, buffer);
                } finally { renderer.SetPropertyBlock(old); }
                var normal = PlacementColors(item);
                Press(Root.Q<Button>("placed-" + item.id)); yield return Wait();
                var selected = ReadFurnitureView(target, buffer);
                Require(Get<int>("selected") == i && PlacementColors(item).SequenceEqual(normal),
                    ids[i] + " keeps all its original body materials after selection");
                CheckSilhouettePixels(ids[i], target.width, target.height, baseline, marked, selected);
                if (i == 0) yield return Shot(selectedShot);
            }
        } finally { UnityEngine.Object.Destroy(buffer); }
    }

    static void CheckSilhouettePixels(string id, int width, int height, Color32[] before, Color32[] marker, Color32[] selected)
    {
        var body = new bool[before.Length];
        for (int p = 0; p < before.Length; p++) {
            var a = before[p]; var b = marker[p];
            body[p] = (b.r - b.g) - (a.r - a.g) > 38 && (b.b - b.g) - (a.b - a.g) > 38;
        }
        int stable = 0, interior = 0, outsideGreen = 0;
        bool IsGreen(Color32 c) => c.g - c.r > 42 && c.g - c.b > 26;
        for (int y = 4; y < height-4; y++) {
            for (int x = 4; x < width-4; x++) {
                int p = y*width+x; var a = before[p]; var b = selected[p];
                if (body[p] && body[p-1] && body[p+1] && body[p-width] && body[p+width]) {
                    interior++;
                    if (Math.Abs(b.r-a.r) <= 8 && Math.Abs(b.g-a.g) <= 8 && Math.Abs(b.b-a.b) <= 8) stable++;
                } else if (!body[p] && IsGreen(b) && !IsGreen(a)) {
                    bool adjacent = false;
                    for (int d = 1; d <= 4 && !adjacent; d++)
                        adjacent = body[p-d] || body[p+d] || body[p-width*d] || body[p+width*d];
                    if (adjacent) outsideGreen++;
                }
            }
        }
        Require(interior >= 12 && stable >= interior*.95f && outsideGreen >= 8,
            $"{id}: selected camera image preserves {stable}/{interior} body pixels and draws {outsideGreen} green pixels outside the model");
    }
}
