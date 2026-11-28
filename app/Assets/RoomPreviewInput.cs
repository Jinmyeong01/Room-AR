using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

public partial class RoomPrototype
{
    enum PreviewGesture { None, Move, Rotate, Pan }
    PreviewGesture previewGesture;
    int previewPointer = -1;
    FurnitureData gestureFurniture;
    Transform gestureModel;
    Vector2 gestureStartMouse, gestureStartPosition;
    Vector3 gestureFloorAnchor, gestureStartPan;
    float gestureStartYaw;
    bool gestureStarted, gestureWasDirty;
    float previewZoom = 1;
    Vector3 previewPan;
    string previewProjectId;
    Label previewZoomLabel;
    Label previewHint;
    readonly HashSet<FurnitureData> outsidePreviewFurniture = new();
    Button rotateLeft, rotateRight;
    Slider rotationSlider;

    FurnitureData SelectedFurniture => selected >= 0 && selected < data.furniture.Count ? data.furniture[selected] : null;

    void BindPreviewInput()
    {
        preview.name = "placement-preview";
        preview.focusable = true; preview.tabIndex = 0;
        preview.tooltip = "가구: 드래그 이동 / 오른쪽 드래그 회전 / 휠: 확대·축소 / 빈 곳 또는 가운데 버튼 드래그: 화면 이동 / Q·E: 회전 / Esc: 드래그 취소";
        preview.RegisterCallback<PointerDownEvent>(PreviewPointerDown);
        preview.RegisterCallback<PointerMoveEvent>(PreviewPointerMove);
        preview.RegisterCallback<PointerUpEvent>(e => {
            if (e.pointerId != previewPointer) return;
            EndPreviewGesture(); e.StopPropagation();
        });
        preview.RegisterCallback<PointerCancelEvent>(e => { if (e.pointerId == previewPointer) EndPreviewGesture(); });
        preview.RegisterCallback<PointerCaptureOutEvent>(e => { if (e.pointerId == previewPointer) EndPreviewGesture(); });
        preview.RegisterCallback<DetachFromPanelEvent>(_ => EndPreviewGesture());
        preview.RegisterCallback<WheelEvent>(e => {
            if (screen != 4 || previewPointer >= 0) return;
            ZoomPreview(Mathf.Exp(-Mathf.Clamp(e.delta.y, -10, 10) * .09f), e.mousePosition);
            e.StopPropagation();
        });
        preview.RegisterCallback<KeyDownEvent>(e => {
            if (e.keyCode == KeyCode.Escape && previewPointer >= 0) { CancelPreviewGesture(); e.StopPropagation(); }
            else if (previewPointer < 0 && (e.keyCode == KeyCode.Q || e.keyCode == KeyCode.E)) {
                RotateSelected((e.keyCode == KeyCode.Q ? -1 : 1) * (e.shiftKey ? 90 : 15)); e.StopPropagation();
            }
        });
    }

    void PreviewTools(VisualElement parent)
    {
        var tools = Box(parent, "preview-tools");
        Action(tools, "−", () => ZoomPreview(1 / 1.25f), "preview-tool").tooltip = "축소";
        previewZoomLabel = Label(tools, "100%", "zoom-value");
        Action(tools, "+", () => ZoomPreview(1.25f), "preview-tool").tooltip = "확대";
        Action(tools, "전체 보기", ResetPreviewView, "preview-tool fit-view");
        rotateLeft = Action(tools, "−15°", () => RotateSelected(-15), "preview-tool");
        rotateRight = Action(tools, "+15°", () => RotateSelected(15), "preview-tool");
        previewHint = Label(parent, "", "preview-hint");
        previewHint.name = "placement-boundary-hint";
        RefreshPreviewTools();
    }

    void UpdatePreviewCamera()
    {
        if (previewProjectId != data.projectId) {
            previewProjectId = data.projectId; previewZoom = 1; previewPan = Vector3.zero;
        }
        float span = Mathf.Max(data.w, data.d);
        bool manual = data.roomInput == "manual";
        float centerY = manual && !top ? data.h * .5f : 0f;
        var center = new Vector3(data.w / 2, centerY, data.d / 2) + previewPan;
        var cameraOffset = top ? Vector3.up * (span * 1.4f + (manual ? data.h : 0f))
            : new Vector3(data.w * .9f, span, -data.d * 1.3f);
        if (manual && !top) cameraOffset += cameraOffset.normalized * data.h;
        cam.transform.position = center + cameraOffset;
        // A fixed up vector keeps plan-view X right and Z up, even directly overhead.
        cam.transform.LookAt(center, top ? Vector3.forward : Vector3.up);
        cam.orthographic = true;
        cam.orthographicSize = (manual && !top ? Mathf.Max(span * .8f, data.h * .65f) : span * .8f) / previewZoom;
        cam.rect = new Rect(0, 0, 1, 1);
        RefreshPreviewTools();
    }
    void RefreshPreviewTools()
    {
        if (previewZoomLabel != null) previewZoomLabel.text = Mathf.RoundToInt(previewZoom * 100) + "%";
        bool canRotate = SelectedFurniture != null && !SelectedFurniture.removed;
        rotateLeft?.SetEnabled(canRotate); rotateRight?.SetEnabled(canRotate);
    }
    void RefreshPlacementHint()
    {
        if (screen != 4 || previewHint == null) return;
        int count = outsidePreviewFurniture.Count;
        previewHint.EnableInClassList("outside-room", count > 0);
        if (count > 0) previewHint.text = $"방 밖의 가구 {count}개 · 안으로 옮겨 주세요";
        else previewHint.text = Application.isMobilePlatform ? "가구를 끌어 이동 · 빈 곳을 끌어 화면 이동" : "가구 드래그로 이동 · 휠로 확대·축소";
    }
    void ZoomPreview(float factor, Vector2? anchor = null)
    {
        if (screen != 4 || previewPointer >= 0) return;
        Vector3 before = default;
        bool anchored = anchor.HasValue && PreviewFloor(anchor.Value, out before);
        previewZoom = Mathf.Clamp(previewZoom * factor, .5f, 6);
        UpdatePreviewCamera();
        if (anchored && PreviewFloor(anchor.Value, out var after)) { previewPan += before - after; UpdatePreviewCamera(); }
    }
    void ResetPreviewView() {
        EndPreviewGesture(); previewZoom = 1; previewPan = Vector3.zero; UpdatePreviewCamera();
    }
    bool PreviewRay(Vector2 panelPosition, out Ray ray)
    {
        ray = default;
        if (preview == null || cam == null || !cam.enabled) return false;
        var rect = preview.contentRect;
        if (rect.width < 1 || rect.height < 1) return false;
        var p = preview.WorldToLocal(panelPosition);
        ray = cam.ViewportPointToRay(new Vector3((p.x - rect.x) / rect.width, 1 - (p.y - rect.y) / rect.height, 0));
        return true;
    }
    bool PreviewFloor(Vector2 panelPosition, out Vector3 point)
    {
        point = default;
        if (!PreviewRay(panelPosition, out var ray) || !new Plane(Vector3.up, Vector3.zero).Raycast(ray, out float t)) return false;
        point = ray.GetPoint(t); return true;
    }
    int PickFurniture(Vector2 panelPosition)
    {
        if (!PreviewRay(panelPosition, out var ray)) return -1;
        float nearest = float.PositiveInfinity; int hit = -1;
        for (int m = 0; m < models.Count; m++) {
            foreach (var filter in models[m].GetComponentsInChildren<MeshFilter>()) {
                if (PreviewMeshPicking.Intersect(ray, filter, nearest, out float distance)) {
                    nearest = distance; hit = modelIndices[m];
                }
            }
        }
        return hit;
    }
    Transform ModelFor(FurnitureData furniture)
    {
        int index = data.furniture.IndexOf(furniture);
        int model = modelIndices.IndexOf(index);
        return model >= 0 && model < models.Count ? models[model].transform : null;
    }
    void PreviewPointerDown(PointerDownEvent e)
    {
        if (screen != 4 || previewPointer >= 0 || e.button < 0 || e.button > 2) return;
        int hit = e.button == 2 ? -1 : PickFurniture(e.position);
        if (e.button == 1 && hit < 0) return;
        if (!PreviewFloor(e.position, out var point)) return;
        if (hit >= 0) {
            selected = hit;
            RefreshEditorSelection();
            gestureFurniture = SelectedFurniture; gestureModel = ModelFor(gestureFurniture);
            gestureStartPosition = new Vector2(gestureFurniture.x, gestureFurniture.z);
            gestureStartYaw = gestureFurniture.yaw;
            previewGesture = e.button == 1 ? PreviewGesture.Rotate : PreviewGesture.Move;
        } else { gestureFurniture = null; gestureModel = null; previewGesture = PreviewGesture.Pan; }
        gestureFloorAnchor = point; gestureStartPan = previewPan; gestureStartMouse = e.position;
        gestureStarted = false; gestureWasDirty = dirty;
        previewPointer = e.pointerId;
        preview.Focus(); preview.CapturePointer(e.pointerId); e.StopPropagation();
    }
    void PreviewPointerMove(PointerMoveEvent e)
    {
        if (e.pointerId != previewPointer || previewGesture == PreviewGesture.None) return;
        Vector2 delta = (Vector2)e.position - gestureStartMouse;
        if (!gestureStarted && delta.sqrMagnitude < 9) return;
        gestureStarted = true;
        if (previewGesture == PreviewGesture.Pan) {
            if (PreviewFloor(e.position, out var point)) { previewPan += gestureFloorAnchor - point; UpdatePreviewCamera(); }
        } else if (gestureFurniture != null && gestureModel != null) {
            if (previewGesture == PreviewGesture.Rotate) {
                float angle = gestureStartYaw + delta.x * .75f;
                if (e.shiftKey) angle = Mathf.Round(angle / 15) * 15;
                ApplyFurniturePose(gestureFurniture, gestureModel, gestureFurniture.x, gestureFurniture.z, angle);
            } else if (PreviewFloor(e.position, out var point)) {
                var move = point - gestureFloorAnchor;
                ApplyFurniturePose(gestureFurniture, gestureModel, gestureStartPosition.x + move.x, gestureStartPosition.y + move.z, gestureStartYaw);
            }
        }
        e.StopPropagation();
    }
    void EndPreviewGesture()
    {
        int pointer = previewPointer;
        previewPointer = -1; previewGesture = PreviewGesture.None; gestureFurniture = null; gestureModel = null;
        if (pointer >= 0 && preview != null && preview.HasPointerCapture(pointer)) preview.ReleasePointer(pointer);
    }
    void CancelPreviewGesture()
    {
        if (gestureFurniture != null && gestureModel != null)
            ApplyFurniturePose(gestureFurniture, gestureModel, gestureStartPosition.x, gestureStartPosition.y, gestureStartYaw);
        previewPan = gestureStartPan; dirty = gestureWasDirty;
        EndPreviewGesture(); UpdatePreviewCamera();
    }
    void OnApplicationFocus(bool focused) { if (!focused) EndPreviewGesture(); }

    Color FurnitureTint(FurnitureData item)
    {
        if (outsidePreviewFurniture.Contains(item)) return new Color(.95f, .075f, .095f);
        return item == SelectedFurniture ? new Color(.66f, .49f, .30f) : new Color(.55f, .57f, .53f);
    }
    void RefreshFurnitureTint(FurnitureData item, Transform model)
    {
        var color = FurnitureTint(item);
        foreach (var renderer in model.GetComponentsInChildren<Renderer>())
            FurnitureVisualMeshes.SetTint(renderer, color);
    }
    void RefreshEditorSelection()
    {
        // Keep the preview element and pointer capture alive; only rebuild the controls.
        for (int m = 0; m < models.Count; m++)
            RefreshFurnitureTint(data.furniture[modelIndices[m]], models[m].transform);
        body.Clear(); footer.Clear(); EditorForm(); RefreshPreviewTools();
    }
    void RotateSelected(float degrees)
    {
        if (screen != 4 || previewPointer >= 0 || SelectedFurniture == null || SelectedFurniture.removed) return;
        var f = SelectedFurniture;
        ApplyFurniturePose(f, ModelFor(f), f.x, f.z, f.yaw + degrees);
    }
    void ApplyFurniturePose(FurnitureData f, Transform model, float x, float z, float yaw)
    {
        if (model == null || float.IsNaN(x) || float.IsNaN(z) || float.IsNaN(yaw) ||
            float.IsInfinity(x) || float.IsInfinity(z) || float.IsInfinity(yaw)) return;
        yaw = Mathf.Repeat(yaw, 360);
        if (Mathf.Abs(f.x - x) < .00001f && Mathf.Abs(f.z - z) < .00001f && Mathf.Abs(Mathf.DeltaAngle(f.yaw, yaw)) < .00001f) return;
        f.x = x; f.z = z; f.yaw = yaw; dirty = true;
        model.localPosition = new Vector3(x, 0, z); model.localRotation = Quaternion.Euler(0, yaw, 0);
        bool boundaryChanged = FurnitureInsideRoom(f) ? outsidePreviewFurniture.Remove(f) : outsidePreviewFurniture.Add(f);
        if (boundaryChanged) {
            RefreshFurnitureTint(f, model);
            RefreshPlacementHint();
        }
        SyncPoseFields(); body?.Q<RoomDiagram>()?.MarkDirtyRepaint();
    }
    void SyncPoseFields()
    {
        var f = SelectedFurniture;
        if (screen != 4 || f == null) return;
        body?.Q<FloatField>("가로 X (m)")?.SetValueWithoutNotify(f.x);
        body?.Q<FloatField>("세로 Z (m)")?.SetValueWithoutNotify(f.z);
        body?.Q<FloatField>("회전 (°)")?.SetValueWithoutNotify(f.yaw);
        rotationSlider?.SetValueWithoutNotify(Mathf.Repeat(f.yaw, 360));
    }
    void AddRotationControls()
    {
        var f = SelectedFurniture;
        rotationSlider = new Slider(0, 360) { name = "furniture-rotation", value = Mathf.Repeat(f.yaw, 360) };
        rotationSlider.AddToClassList("rotation-slider"); body.Add(rotationSlider);
        rotationSlider.SetEnabled(!f.removed);
        rotationSlider.RegisterValueChangedCallback(e => {
            if (screen == 4 && !f.removed && previewPointer < 0) ApplyFurniturePose(f, ModelFor(f), f.x, f.z, e.newValue);
        });
        var row = Box(body, "rotation-actions");
        Action(row, "−90°", () => RotateSelected(-90), "preview-tool").SetEnabled(!f.removed);
        Action(row, "+90°", () => RotateSelected(90), "preview-tool").SetEnabled(!f.removed);
        Action(row, "회전 초기화", () => RotateSelected(-f.yaw), "preview-tool").SetEnabled(!f.removed);
    }
}

// Selection only: intersects the visible triangles without introducing physics/collision models.
public static class PreviewMeshPicking
{
    public static bool Intersect(Ray worldRay, MeshFilter filter, float limit, out float distance)
    {
        distance = limit;
        var renderer = filter.GetComponent<Renderer>(); var mesh = filter.sharedMesh;
        if (!filter.gameObject.activeInHierarchy || renderer == null || !renderer.enabled || mesh == null || !mesh.isReadable ||
            !renderer.bounds.IntersectRay(worldRay, out _)) return false;
        var matrix = filter.transform.worldToLocalMatrix;
        var origin = matrix.MultiplyPoint3x4(worldRay.origin);
        // Keep this direction unnormalized: t then remains distance along the original world ray.
        var direction = matrix.MultiplyVector(worldRay.direction);
        var vertices = mesh.vertices; var indices = mesh.triangles; bool found = false;
        for (int i = 0; i < indices.Length; i += 3) {
            var a = vertices[indices[i]]; var ab = vertices[indices[i + 1]] - a; var ac = vertices[indices[i + 2]] - a;
            var p = Vector3.Cross(direction, ac); float determinant = Vector3.Dot(ab, p);
            if (Mathf.Abs(determinant) < 1e-10f) continue;
            float inv = 1 / determinant; var offset = origin - a;
            float u = Vector3.Dot(offset, p) * inv; if (u < 0 || u > 1) continue;
            var q = Vector3.Cross(offset, ab); float v = Vector3.Dot(direction, q) * inv;
            if (v < 0 || u + v > 1) continue;
            float t = Vector3.Dot(ac, q) * inv;
            if (t < 0 || t >= distance) continue;
            distance = t; found = true;
        }
        return found;
    }
}
