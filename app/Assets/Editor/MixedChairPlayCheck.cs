using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.UIElements;

public static partial class LightweightMeshPlayCheck
{
    [Serializable] class FurnitureViewEvidence
    {
        public string room, stage;
        public bool reducedPlanWalls;
        public float renderedWallHeight;
        public FurnitureData[] items;
        public int[] visiblePixels;
    }

    static float PlanWallHeight() =>
        Get<Transform>("world").Find("AI floorplan/AI walls").GetComponent<MeshRenderer>().bounds.size.y;

    static IEnumerator StartCatalogTestRoom(bool analyzed, string titlePrefix, float width, float depth)
    {
        if (Get<int>("screen") != 1) {
            Press("목록"); yield return Wait();
            if (Get<int>("screen") == 12) { Press("저장하지 않고 계속"); yield return Wait(); }
        }
        Press("새 프로젝트"); yield return Wait();
        ownSaves.Add(Path.Combine(Application.persistentDataPath, Data.projectId + ".json"));
        string title = titlePrefix + " " + Data.projectId;
        if (analyzed) {
            Press("도면이 있어요"); yield return Wait();
            Press("분석된 샘플 도면 사용"); yield return Wait();
            Press("도면 확인 · 방 크기 입력"); yield return Wait();
            Root.Query<TextField>().First().value = title;
            Number("너비 (m)", width); yield return Wait();
            Root.Query<Toggle>().ToList().Single(t => t.label == "입력한 너비를 실제 길이로 확인했습니다").value = true;
            Press("가구 등록으로"); yield return Wait();
            Press("배치 편집으로"); yield return Wait();
            Require(Mathf.Abs(PlanWallHeight() - Data.h) < .001f,
                "An empty analyzed plan initially renders the full measured wall height");
        } else {
            Press("도면 없이 직접 만들기"); yield return Wait();
            Root.Query<TextField>().First().value = title;
            PressManual("manual-shape-next"); yield return Wait();
            ManualCm("manual-room-width", width * 100); ManualCm("manual-room-depth", depth * 100);
            PressManual("manual-size-next"); yield return Wait();
            PressManual("manual-finish"); yield return Wait();
        }
        Require(Mathf.Abs(Data.w - width) < .001f && (analyzed || Mathf.Abs(Data.d - depth) < .001f),
            "Measured room dimensions match the catalog test scenario");
        Require(Data.furniture.Count == 0 && !Get<bool>("top"), "Start with an empty 3D " + Data.roomInput + " view");
    }

    static IEnumerator CheckMixedChairProjects()
    {
        var catalog = Products.Where(p => p.type == "의자" && p.HasVisualMesh && !string.IsNullOrEmpty(p.source)).OrderBy(p => p.id).ToArray();
        Require(catalog.Length == 5, "Five distinct catalog chair and stool meshes are available");
        var obscured = new List<string>();
        foreach (bool analyzed in new[] { false, true }) {
            yield return StartCatalogTestRoom(analyzed, "의자 종류별 점검", analyzed ? 12 : 4, 3);
            string title = Data.name;
            for (int i = 0; i < catalog.Length; i++) {
                Press("추가"); yield return Wait();
                Press("제품 목록"); yield return Wait();
                Press("의자"); yield return Wait();
                Press(Row(catalog[i].name)); yield return Wait();
                OpenEditorAfterCatalogChoice(); yield return Wait();
                CheckPlaced(catalog[i], i + 1, "distinct chair catalog");
                if (analyzed)
                    Require(Mathf.Abs(PlanWallHeight() - .25f) < .001f,
                        $"The furnished analyzed plan defaults to 25 cm cutaway walls after addition {i+1}");
                if (i >= 3) {
                    string stage = $"mixed-{Data.roomInput}-{i + 1}";
                    yield return CheckRenderedFurniture(catalog.Take(i + 1).ToArray(), stage, obscured);
                    yield return Shot(stage);
                }
            }
            Press("기기에 저장"); yield return Wait();
            string saved = JsonUtility.ToJson(Data);
            Press("목록"); yield return Wait(); Press(Row(title)); yield return Wait();
            Require(JsonUtility.ToJson(Data) == saved, "All five distinct catalog IDs, poses and sizes survive reopening the " + Data.roomInput + " room");
            if (analyzed)
                Require(Mathf.Abs(PlanWallHeight() - .25f) < .001f, "A reopened furnished plan defaults to cutaway walls");
            yield return CheckRenderedFurniture(catalog, "mixed-" + Data.roomInput + "-reopened", obscured);
            if (analyzed) {
                Press("벽 전체 높이 보기"); yield return Wait();
                Require(Mathf.Abs(PlanWallHeight() - Data.h) < .001f && JsonUtility.ToJson(Data) == saved,
                    "Explicit full walls show their actual physical height without changing the saved scene");
                // A full-height foreground wall can intentionally hide a low stool.
                yield return CheckRenderedFurniture(catalog, "mixed-plan-full-height", null);
                yield return Shot("mixed-plan-full-height");
                Press("벽 낮게 보기"); yield return Wait();
                Require(Mathf.Abs(PlanWallHeight() - .25f) < .001f && JsonUtility.ToJson(Data) == saved,
                    "Returning to cutaway restores the low wall render and keeps every furniture pose");
                yield return CheckRenderedFurniture(catalog, "mixed-plan-cutaway", obscured);
                yield return Shot("mixed-plan-cutaway");
            }

            if (!analyzed) {
                Press("추가"); yield return Wait(); Press("제품 목록"); yield return Wait();
                if (Get<bool>("visualOnly")) { Press("기본 형상도 보기"); yield return Wait(); }
                var basic = Products.Where(p => p.type == "의자" && !p.HasVisualMesh).ToArray();
                for (int i = 0; i < basic.Length; i++) {
                    if (i > 0) { Press("추가"); yield return Wait(); }
                    Press(Row(basic[i].name)); yield return Wait();
                    OpenEditorAfterCatalogChoice(); yield return Wait();
                    var item = Data.furniture.Last();
                    var model = Invoke<Transform>("ModelFor", item);
                    Require(Data.furniture.Count == catalog.Length + i + 1 && item.catalogId == basic[i].id &&
                        model != null && model.GetComponentsInChildren<MeshRenderer>().Length > 1,
                        "Expanded catalog adds the expected basic chair geometry: " + basic[i].id);
                }
            }
        }
        Require(obscured.Count == 0, "Every distinct chair contributed visible pixels in the default or restored cutaway views; obscured: " +
            string.Join(", ", obscured));
    }

    static Color32[] ReadFurnitureView(RenderTexture source, Texture2D buffer)
    {
        var previous = RenderTexture.active;
        try {
            RenderTexture.active = source;
            buffer.ReadPixels(new Rect(0, 0, source.width, source.height), 0, 0);
            return buffer.GetPixels32();
        } finally { RenderTexture.active = previous; }
    }

    static IEnumerator CheckRenderedFurniture(CatalogItem[] products, string stage, List<string> obscured)
    {
        var camera = Get<Camera>("cam");
        var target = camera.targetTexture;
        Require(camera.enabled && target != null && !Get<bool>("top") && Data.furniture.Count == products.Length,
            stage + " uses the active 3D preview with every added furniture instance present");
        var buffer = new Texture2D(target.width, target.height, TextureFormat.RGBA32, false);
        var counts = new int[products.Length];
        try {
            yield return Wait(.2f);
            var baseline = ReadFurnitureView(target, buffer);
            for (int i = 0; i < products.Length; i++) {
                var item = Data.furniture[i];
                var product = products[i];
                var model = Invoke<Transform>("ModelFor", item);
                var expected = product.Place();
                Require(!item.removed && item.catalogId == product.id && item.w == expected.w && item.d == expected.d && item.h == expected.h &&
                    model != null && FurnitureVisualMeshes.TryLoad(product, out var mesh, out _) &&
                    model.GetComponentInChildren<MeshFilter>().sharedMesh == mesh && Invoke<bool>("FurnitureInsideRoom", item),
                    stage + " uses the expected mesh and metric dimensions inside the room: " + product.id);
                for (int j = 0; j < i; j++) {
                    var other = Data.furniture[j];
                    Require(Mathf.Abs(item.x - other.x) >= (item.w + other.w) * .5f - .001f ||
                        Mathf.Abs(item.z - other.z) >= (item.d + other.d) * .5f - .001f,
                        stage + " keeps separate footprints for " + other.catalogId + " and " + item.catalogId);
                }

                // Only change surface tint. The active camera, positions, meshes, shadows,
                // depth testing and walls all remain in the game's usual rendering path.
                var renderer = model.GetComponentInChildren<MeshRenderer>();
                var old = new MaterialPropertyBlock(); renderer.GetPropertyBlock(old);
                try {
                    FurnitureVisualMeshes.SetTint(renderer, Color.magenta);
                    int frame = Time.frameCount;
                    while (Time.frameCount < frame + 2) yield return null;
                    var marked = ReadFurnitureView(target, buffer);
                    int visible = 0;
                    for (int p = 0; p < marked.Length; p++) {
                        var a = baseline[p]; var b = marked[p];
                        if ((b.r - b.g) - (a.r - a.g) > 45 && (b.b - b.g) - (a.b - a.g) > 45) visible++;
                    }
                    counts[i] = visible;
                    string measurement = $"{stage}: {product.id} contributes {visible} depth-tested pixels to the 3D view";
                    if (visible >= 12) Require(true, measurement);
                    else {
                        obscured?.Add(measurement);
                        File.AppendAllText(Path.Combine(output, "progress.log"), measurement + "\n");
                    }
                } finally { renderer.SetPropertyBlock(old); }
            }
        } finally { UnityEngine.Object.Destroy(buffer); }
        File.WriteAllText(Path.Combine(output, stage + ".json"), JsonUtility.ToJson(new FurnitureViewEvidence {
            room = Data.roomInput, stage = stage, reducedPlanWalls = Data.roomInput == "plan" && PlanWallHeight() < Data.h - .001f,
            renderedWallHeight = Data.roomInput == "plan" ? PlanWallHeight() : 0f,
            items = Data.furniture.ToArray(), visiblePixels = counts
        }, true));
    }
}
