using System;
using System.IO;
using UnityEngine;
using UnityEngine.UIElements;

public partial class RoomPrototype
{
    Texture2D planTexture;
    string loadedPlanBytes;
    Mesh planSurface;
    Material planMaterial;
    const int MaxPlanBytes = 8 * 1024 * 1024;
    bool HasPlanImage => !string.IsNullOrEmpty(data.planImageBase64);

    void PlanInput()
    {
        Label(body, "도면 불러오기", "section-title");
        Text("PNG 또는 JPG 도면 이미지를 선택해 주세요.");
        Action(body, HasPlanImage ? "다른 도면 이미지 선택" : "도면 이미지 선택", OpenPlanPicker, "primary").SetEnabled(!planAnalyzing);
        Action(body, "분석된 샘플 도면 사용", UseDemoFloorplan, "secondary").SetEnabled(!planAnalyzing);
        AddRegistrySettings(body);
        if (HasPlanImage) {
            AddPlanPreview(body);
            Label(body, data.planImageName, "meta");
            Action(body, "도면 이미지 제거", () => {
                CancelPlanAnalysis();data.floorplan=null;data.planScaleConfirmed=false;ReleaseAnalyzedPlanAssets();
                data.planImageBase64 = ""; data.planImageName = ""; dirty = true; ReleasePlanAssets(); Draw();
            }, "text-action").SetEnabled(!planAnalyzing);
        }
        if(planAnalyzing) {
            Label(body,planAnalysisState,"note");Action(body,"분석 취소",CancelPlanAnalysis,"secondary");
        } else if(HasPlanImage) {
            Action(body,HasAnalyzedPlan?"도면 다시 분석":"도면 AI 분석",StartPlanAnalysis,"secondary");
            if(!string.IsNullOrEmpty(planAnalysisState))Label(body,planAnalysisState,"note");
        }
        if(HasAnalyzedPlan) {
            AddAnalysisPreview(body);
            if(data.floorplan.pipelineVersion!="original-grid-wall-cleanup-v1")
                Label(body,"벽 모양 개선을 적용하려면 ‘도면 다시 분석’을 눌러 주세요. 기존 가구 배치는 유지됩니다.","note");
            Label(body,$"실내 영역 {data.floorplan.rooms.Length}개 · 빨강: 벽 / 파랑: 문 위치 / 초록: 창문 위치","meta");
        }
        Label(body, "AI가 도면의 벽과 실내 영역을 추정합니다. 다음 단계에서 도면 전체의 실제 너비와 벽 높이를 확인해 주세요. 방 구분이나 얇은 벽은 원본과 다를 수 있습니다.", "note");
        Action(body, "구성 방법 다시 선택", () => Go(10), "text-action");
        Action(footer, "도면 확인 · 방 크기 입력", () => Go(2), "primary").SetEnabled(HasAnalyzedPlan && !planAnalyzing);
    }
    void UseDemoFloorplan()
    {
        if (planAnalyzing) return;
        try {
            var image = Resources.Load<TextAsset>("DemoFloorplan/plan");
            var geometry = Resources.Load<TextAsset>("DemoFloorplan/geometry");
            if (image == null || geometry == null) throw new InvalidDataException("샘플 자료가 없습니다.");
            var plan = JsonUtility.FromJson<AnalyzedFloorplan>(geometry.text);
            FloorplanGeometry.Validate(plan);
            string encoded = Convert.ToBase64String(image.bytes);
            if (!string.Equals(PlanImageHash(encoded), plan.imageSha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("샘플 사진과 분석 결과가 일치하지 않습니다.");
            ReleasePlanAssets();
            ReleaseAnalyzedPlanAssets();
            data.roomInput = "plan";
            data.planImageName = "샘플 도면.png";
            data.planImageBase64 = encoded;
            data.floorplan = plan;
            data.selectedPlanRoom = plan.rooms[0].id;
            data.planScaleConfirmed = false;
            data.d = data.w * plan.depth / plan.width;
            planAnalysisState = $"기존 CubiCasa 분석 결과에서 실내 {plan.rooms.Length}개를 불러왔습니다.";
            dirty = true;
            message = planAnalysisState;
            Draw();
        } catch (Exception ex) { message = "샘플 도면 불러오기 실패: " + ex.Message; }
    }
    bool ImportPlanImage(string path)
    {
        Texture2D texture = null;
        try {
            string extension = Path.GetExtension(path).ToLowerInvariant();
            if (extension != ".png" && extension != ".jpg" && extension != ".jpeg")
                throw new InvalidDataException("PNG 또는 JPG 파일을 선택해 주세요.");
            var file = new FileInfo(path);
            if (!file.Exists || file.Length == 0 || file.Length > MaxPlanBytes)
                throw new InvalidDataException("8 MB 이하의 도면 이미지를 선택해 주세요.");
            var bytes = File.ReadAllBytes(path);
            PlanImageDimensions.Validate(bytes);
            texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            if (!texture.LoadImage(bytes) || texture.width > 8192 || texture.height > 8192 || (long)texture.width * texture.height > 16000000)
                throw new InvalidDataException("도면을 읽지 못했습니다. 1,600만 화소 이하의 PNG/JPG를 선택해 주세요.");
            string encoded = Convert.ToBase64String(bytes);
            CancelPlanAnalysis();data.floorplan=null;data.planScaleConfirmed=false;ReleaseAnalyzedPlanAssets();planAnalysisState="";
            ReleasePlanAssets();
            planTexture = texture; texture = null; loadedPlanBytes = encoded;
            data.planImageBase64 = encoded; data.planImageName = Path.GetFileName(path); data.roomInput = "plan";
            dirty = true; message = "도면을 불러왔습니다."; Draw(); StartPlanAnalysis(); return true;
        } catch (Exception e) { message = "도면 불러오기 실패: " + e.Message; return false; }
        finally { if (texture != null) Destroy(texture); }
    }
    Texture2D GetPlanTexture()
    {
        if (!HasPlanImage) return null;
        if (planTexture != null && loadedPlanBytes == data.planImageBase64) return planTexture;
        ReleasePlanAssets();
        try {
            if (data.planImageBase64.Length > (MaxPlanBytes + 2) / 3 * 4) return null;
            var bytes = Convert.FromBase64String(data.planImageBase64);
            PlanImageDimensions.Validate(bytes);
            planTexture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            if (!planTexture.LoadImage(bytes)) { ReleasePlanAssets(); return null; }
            loadedPlanBytes = data.planImageBase64; return planTexture;
        } catch { ReleasePlanAssets(); return null; }
    }
    void AddPlanPreview(VisualElement parent)
    {
        var texture = GetPlanTexture();
        if (texture == null) { Label(parent, "저장된 도면을 읽을 수 없습니다. 이미지를 다시 선택해 주세요.", "note"); return; }
        var image = new Image { image = texture, scaleMode = ScaleMode.ScaleToFit, name = "floorplan-image-preview" };
        image.AddToClassList("floorplan-image"); parent.Add(image);
    }
    void AddPlanSurface()
    {
        if (data.roomInput != "plan") return;
        var texture = GetPlanTexture(); if (texture == null) return;
        if (planSurface == null) {
            planSurface = new Mesh { name = "Reference floorplan plane" };
            planSurface.vertices = new[] { Vector3.zero, Vector3.forward, Vector3.one - Vector3.up, Vector3.right };
            planSurface.uv = new[] { Vector2.zero, Vector2.up, Vector2.one, Vector2.right };
            planSurface.triangles = new[] { 0, 1, 2, 0, 2, 3 }; planSurface.RecalculateNormals(); planSurface.RecalculateBounds();
        }
        if (planMaterial == null) {
            var shader = Shader.Find("Universal Render Pipeline/Unlit");
            if (shader == null) shader = Shader.Find("Unlit/Texture");
            if (shader == null) { message = "도면 표시용 셰이더를 찾지 못했습니다."; return; }
            planMaterial = new Material(shader);
        }
        planMaterial.mainTexture = texture;
        if (planMaterial.HasProperty("_BaseMap")) planMaterial.SetTexture("_BaseMap", texture);
        if (planMaterial.HasProperty("_BaseColor")) planMaterial.SetColor("_BaseColor", Color.white);
        var plane = new GameObject("Reference floorplan image"); plane.transform.SetParent(world, false);
        plane.transform.localScale = new Vector3(data.w, 1, data.d);
        plane.AddComponent<MeshFilter>().sharedMesh = planSurface;
        plane.AddComponent<MeshRenderer>().sharedMaterial = planMaterial;
        // This is a reference image, not automatically reconstructed wall geometry or a collider.
    }
    void ReleasePlanAssets()
    {
        if (planTexture != null) Destroy(planTexture);
        if (planSurface != null) Destroy(planSurface);
        if (planMaterial != null) Destroy(planMaterial);
        planTexture = null; planSurface = null; planMaterial = null; loadedPlanBytes = null;
    }
}
