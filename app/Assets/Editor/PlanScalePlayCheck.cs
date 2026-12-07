using System;
using System.Collections;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.UIElements;

public static partial class LightweightMeshPlayCheck
{
    // Living room marked OH in the bundled CubiCasa source SVG for plan 1506.
    const float SampleLivingRoomWidth = 5.94f;

    static Toggle ScaleConfirmation => Root.Query<Toggle>().ToList()
        .Single(t => t.label == "입력한 너비를 실제 길이로 확인했습니다");

    static void CheckPlanCameraFit(string stage)
    {
        var camera = Get<Camera>("cam");
        float topY = Mathf.Max(PlanWallHeight(), Data.furniture.Where(f => !f.removed).Select(f => f.h).DefaultIfEmpty().Max());
        bool Fits(Vector3 v) {
            var p = camera.WorldToViewportPoint(v);
            return p.z > camera.nearClipPlane && p.x > .005f && p.x < .995f && p.y > .005f && p.y < .995f;
        }
        Require(Get<float>("previewZoom") == 1 && Get<Vector3>("previewPan") == Vector3.zero &&
                Get<Vector2>("previewOrbit") == Vector2.zero && !Get<bool>("top") &&
                !Get<bool>("orbitMode") && Root.Q<Label>(className: "zoom-value").text == "100%",
                stage + " starts in the fitted 3D view at 100%");
        bool RoomFits() => new[] {0f, Data.w}.All(x => new[] {-.04f, topY}.All(y =>
            new[] {0f, Data.d}.All(z => Fits(new Vector3(x, y, z)))));
        Require(RoomFits(), stage + " fits all eight building corners in the actual preview");
        float actualAspect = camera.aspect;
        try {
            foreach (float aspect in new[] {.55f, 2f}) {
                camera.aspect = aspect;
                Invoke<object>("UpdatePreviewCamera");
                Require(RoomFits(), stage + " also fits the full building at aspect " + aspect);
            }
        } finally {
            camera.aspect = actualAspect;
            Invoke<object>("UpdatePreviewCamera");
        }
    }

    static float LivingRoomSpan(PlanRegion room)
    {
        return room.rectangles.Max(r => r.x + r.w) - room.rectangles.Min(r => r.x);
    }

    static void CheckSampleChair(PlanRegion room)
    {
        var f = Data.furniture.Single();
        var model = Invoke<Transform>("ModelFor", f);
        var filter = model.GetComponentInChildren<MeshFilter>();
        var rendered = Vector3.Scale(filter.sharedMesh.bounds.size, filter.transform.lossyScale);
        Require(f.catalogId == "CHAIR-003" && filter.sharedMesh.triangles.Length == 54000 &&
                Vector3.Distance(rendered, new Vector3(.52f, .96f, .59f)) < .001f,
                "BERGMUND's rendered 18,000-triangle mesh measures 52 × 59 × 96 cm (width × depth × height)");
        float roomWidth = Get<Transform>("world").Find("AI floorplan/AI room " + room.id)
            .GetComponent<Renderer>().bounds.size.x;
        float scale = Data.w / Data.floorplan.width;
        Require(Mathf.Abs(roomWidth - SampleLivingRoomWidth) < .002f &&
                Mathf.Abs(rendered.x / roomWidth - .52f / SampleLivingRoomWidth) < .0001f &&
                FloorplanGeometry.Contains(room.rectangles, f.x / scale, f.z / scale),
                "Actual chair and living-room renderer retain the measured 0.52 m / 5.94 m width ratio");
    }

    static IEnumerator CheckPlanMeasurement()
    {
        Press("구매자"); yield return Wait();
        Press("새 프로젝트"); yield return Wait();
        ownSaves.Add(Path.Combine(Application.persistentDataPath, Data.projectId + ".json"));
        Press("도면이 있어요"); yield return Wait();
        Press("분석된 샘플 도면 사용"); yield return Wait();
        Press("도면 확인 · 방 크기 입력"); yield return Wait();
        var plan = Data.floorplan;
        var living = plan.rooms.OrderByDescending(r => r.areaPixels).First();
        int index = Array.IndexOf(plan.rooms, living);
        float expectedWidth = SampleLivingRoomWidth * plan.width / LivingRoomSpan(living);
        Require(plan.width == 1357 && living.label == "거실" && LivingRoomSpan(living) == 643,
                "Offline sample displays the original 1357px plan and its 643px living room");
        Require(Root.Q<DropdownField>("plan-calibration-reference").index == 0 &&
                Mathf.Abs(Root.Q<FloatField>("너비 (m)").value - expectedWidth) < .01f,
                "The sample reference comes from the actual living-room annotation");
        Root.Query<TextField>().First().value = "도면 단위 점검 " + Data.projectId;
        ScaleConfirmation.value = true;
        Press("가구 등록으로"); yield return Wait();
        Require(Mathf.Abs(Data.w - expectedWidth) < .01f && Data.planScaleConfirmed,
                "Accepting the source measurement sets the building's full width");
        yield return ChooseCatalogFurniture(Product("CHAIR-003"));
        CheckSampleChair(living);
        CheckPlanCameraFit("Sample");
        yield return Shot("plan-scale-01-measured");

        // Materialize an old confirmed 4m file, then open it through the real project list.
        var f = Data.furniture.Single();
        var legacy = new RoomData { name = "이전 4m 도면 점검 " + Guid.NewGuid().ToString("N"),
            w = 4, d = 4f * plan.depth / plan.width, h = Data.h, roomInput = "plan",
            planImageBase64 = Data.planImageBase64, planImageName = Data.planImageName,
            floorplan = plan, selectedPlanRoom = living.id, planScaleConfirmed = true };
        var old = Product("CHAIR-003").Place();
        old.x = f.x * 4 / Data.w; old.z = f.z * 4 / Data.w; old.yaw = 30;
        legacy.furniture.Add(old);
        string path = Path.Combine(Application.persistentDataPath, legacy.projectId + ".json");
        ownSaves.Add(path);
        File.WriteAllText(path, JsonUtility.ToJson(legacy));
        Press("기기에 저장"); yield return Wait(); Press("목록"); yield return Wait();
        Press(Row(legacy.name)); yield return Wait();
        Require(Get<int>("screen") == 4 && Data.w == 4 && Data.furniture.Single().x == old.x,
                "Opening an old confirmed four-metre layout preserves its saved position and scale");
        yield return Shot("plan-scale-02-legacy");
        Press("+"); yield return Wait();
        Require(Get<float>("previewZoom") > 1, "Old layout can be zoomed before recalibration");
        Press("방 치수 수정"); yield return Wait();
        Require(Get<int>("screen") == 2, "A saved analyzed layout opens metric calibration directly");
        Root.Q<DropdownField>("plan-calibration-reference").index = index + 1;
        Number("너비 (m)", SampleLivingRoomWidth); yield return Wait();
        Require(Data.w == 4 && Data.furniture.Single().x == old.x,
                "Changing a reference stays in the calibration form until confirmed");
        yield return Shot("plan-scale-03-calibration");
        ScaleConfirmation.value = true; Press("배치에 적용"); yield return Wait();
        Require(Get<int>("screen") == 4, "Applying a correction returns directly to the existing layout");
        var fixedItem = Data.furniture.Single();
        Require(Mathf.Abs(Data.w - expectedWidth) < .01f &&
                Mathf.Abs(Data.d - expectedWidth * plan.depth / plan.width) < .01f &&
                Mathf.Abs(old.x / 4 - fixedItem.x / Data.w) < .0001f &&
                Mathf.Abs(old.z / 4 - fixedItem.z / Data.w) < .0001f &&
                fixedItem.yaw == old.yaw && fixedItem.w == old.w && fixedItem.d == old.d && fixedItem.h == old.h,
                "Recalibration preserves furniture image coordinates, real dimensions and 30-degree yaw");
        CheckSampleChair(living);
        CheckPlanCameraFit("Corrected legacy layout");
        yield return Shot("plan-scale-04-corrected");
        Press("기기에 저장"); yield return Wait(); var state = JsonUtility.ToJson(Data);
        Press("목록"); yield return Wait(); Press(Row(legacy.name)); yield return Wait();
        Require(JsonUtility.ToJson(Data) == state && Data.planScaleConfirmed,
                "Saved correction reloads without restoring four metres or rescaling furniture twice");

        // Offline replay of a completed upload. Only the image/masks are available; no scale was supplied.
        var uploaded = new RoomData { name = "업로드 축척 입력 점검 " + Guid.NewGuid().ToString("N"),
            w = 4, d = 3, h = 2.5f, roomInput = "plan", floorplan = plan, selectedPlanRoom = living.id,
            planImageBase64 = Data.planImageBase64, planImageName = "내 도면.png", planScaleConfirmed = false };
        string uploadPath = Path.Combine(Application.persistentDataPath, uploaded.projectId + ".json");
        ownSaves.Add(uploadPath);
        File.WriteAllText(uploadPath, JsonUtility.ToJson(uploaded));
        Press("목록"); yield return Wait(); Press(Row(uploaded.name)); yield return Wait();
        var length = Root.Q<FloatField>("너비 (m)");
        var apply = Root.Q<Button>("plan-calibration-apply");
        Require(Get<int>("screen") == 2 && length.value == 0 && !ScaleConfirmation.enabledSelf && !apply.enabledSelf,
                "An analyzed upload with no measured scale opens calibration and cannot accept the old 4m default");
        length.value = 4;
        Require(ScaleConfirmation.enabledSelf && !apply.enabledSelf,
                "Entering a real measured width enables confirmation while awaiting explicit acceptance");
        ScaleConfirmation.value = true; Press(apply); yield return Wait();
        Require(Get<int>("screen") == 4 && Data.planScaleConfirmed && Data.w == 4 &&
                Mathf.Abs(Data.d - 4f * plan.depth / plan.width) < .001f,
                "An explicitly measured 4m upload is accepted exactly at its real scale");
    }
}
