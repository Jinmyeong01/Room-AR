using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

public partial class RoomPrototype
{
    enum PreviewGesture { None, Move, Rotate, Pan, Orbit }
    PreviewGesture previewGesture;
    int previewPointer = -1;
    int previewEscapeFrame = -1;
    FurnitureData gestureFurniture;
    Transform gestureModel;
    Vector2 gestureStartMouse, gestureStartPosition;
    Vector3 gestureFloorAnchor, gestureStartPan;
    float gestureStartYaw;
    bool gestureStarted, gestureWasDirty, blockedDrag;
    float previewZoom = 1;
    Vector3 previewPan;
    Vector2 previewOrbit, gestureStartOrbit;
    bool orbitMode;
    Button orbitToggle;
    ManualRoomView previewRoomShell;
    string previewProjectId;
    Label previewZoomLabel;
    Label previewHint;
    readonly HashSet<FurnitureData> outsidePreviewFurniture = new();
    Button rotateLeft, rotateRight;
    Slider rotationSlider;

    bool EditableRoomPreview => preview != null && (screen == 3 || screen == 4);
    FurnitureData SelectedFurniture => selected >= 0 && selected < data.furniture.Count ? data.furniture[selected] : null;

    void BindPreviewInput()
    {
        preview.name = "placement-preview";
        previewHint = null; previewZoomLabel = null; rotateLeft = null; rotateRight = null;
        preview.focusable = true; preview.tabIndex = 0;
        preview.tooltip = "가구를 드래그해 이동 · 가구 오른쪽 드래그 또는 Q/E로 회전 · 휠로 확대·축소 · Esc로 드래그 취소"
            + (top ? " · 빈 곳을 끌어 화면 이동" : " · 빈 곳을 끌어 방 회전 · 가운데 버튼을 끌어 화면 이동");
        preview.RegisterCallback<PointerDownEvent>(PreviewPointerDown);
        preview.RegisterCallback<PointerMoveEvent>(PreviewPointerMove);
        preview.RegisterCallback<PointerUpEvent>(e => {
            if (e.pointerId != previewPointer) return;
            EndPreviewGesture(); e.StopPropagation();
        });
        preview.RegisterCallback<PointerCancelEvent>(e => { if (e.pointerId == previewPointer) CancelPreviewGesture(); });
        preview.RegisterCallback<PointerCaptureOutEvent>(e => { if (e.pointerId == previewPointer) CancelPreviewGesture(); });
        preview.RegisterCallback<DetachFromPanelEvent>(_ => EndPreviewGesture());
        preview.RegisterCallback<WheelEvent>(e => {
            if (!EditableRoomPreview || previewPointer >= 0) return;
            if (screen == 3 && !WideDesign) return;
            ZoomPreview(Mathf.Exp(-Mathf.Clamp(e.delta.y, -10, 10) * .09f), e.mousePosition);
            e.StopPropagation();
        });
        preview.RegisterCallback<KeyDownEvent>(e => {
            if (e.keyCode == KeyCode.Escape && CancelPreviewOnBack()) e.StopPropagation();
            else if (previewPointer < 0 && (e.keyCode == KeyCode.Q || e.keyCode == KeyCode.E)) {
                RotateSelected((e.keyCode == KeyCode.Q ? -1 : 1) * (e.shiftKey ? 90 : 15)); e.StopPropagation();
            }
        });
    }

    void AddOrbitToggle(VisualElement toolbar)
    {
        orbitToggle = Action(toolbar, "방 회전", () => {
            EndPreviewGesture();
            orbitMode = !orbitMode;
            RefreshPreviewTools();
            RefreshPlacementHint();
        }, "preview-tool");
        orbitToggle.name = "room-orbit-toggle";
        orbitToggle.tooltip = "방을 둘러보려면 켜고 화면을 드래그하세요. 다시 누르면 가구를 옮길 수 있습니다.";
    }

    void AddViewOptions(VisualElement parent, VisualElement toolbar)
    {
        var menu = Box(parent, "view-options-menu");
        menu.name = "view-options-menu";
        menu.style.display = DisplayStyle.None;
        var toggle = Action(toolbar, "보기 옵션", () => {
            bool open = menu.style.display.value == DisplayStyle.None;
            menu.style.display = open ? DisplayStyle.Flex : DisplayStyle.None;
        }, "preview-tool");
        toggle.name = "view-options";
        AddOrbitToggle(menu);
        Label(menu, "가구 위에서도 방을 돌릴 수 있어요.", "view-option-caption");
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
            previewProjectId = data.projectId;
            ResetPreviewFraming();
        }
        float span = Mathf.Max(data.w, data.d);
        bool manual = data.roomInput == "manual";
        bool fitPlan = HasAnalyzedPlan && preview != null;
        float centerY = manual && !top ? data.h * .5f : 0f;
        var planExtents = Vector3.zero;
        if (fitPlan) {
            float visibleHeight = ShowLowPlanWalls ? Mathf.Min(.25f, data.h) : data.h;
            foreach (var item in data.furniture)
                if (!item.removed) visibleHeight = Mathf.Max(visibleHeight, item.h);
            // The analyzed floor mesh includes the four centimetres below floor level.
            centerY = (visibleHeight - .04f) * .5f;
            planExtents = new Vector3(data.w, visibleHeight + .04f, data.d) * .5f;
        }
        var center = new Vector3(data.w / 2, centerY, data.d / 2) + previewPan;
        var cameraOffset = top ? Vector3.up * (span * 1.4f + (manual ? data.h : 0f))
            : new Vector3(data.w * .9f, span, -data.d * 1.3f);
        if (!top) {
            if (manual) cameraOffset += cameraOffset.normalized * data.h;
            float defaultPitch = 90f - Vector3.Angle(cameraOffset, Vector3.up);
            previewOrbit.y = Mathf.Clamp(defaultPitch + previewOrbit.y, 15f, 80f) - defaultPitch;
            var pitchAxis = Vector3.Cross(cameraOffset, Vector3.up).normalized;
            cameraOffset = Quaternion.AngleAxis(previewOrbit.x, Vector3.up)
                * (Quaternion.AngleAxis(previewOrbit.y, pitchAxis) * cameraOffset);
        }
        if (fitPlan) {
            var direction = cameraOffset.normalized;
            float reach = ProjectedHalfExtent(planExtents, direction);
            float distance = Mathf.Max(cameraOffset.magnitude, reach + cam.nearClipPlane + 1f);
            cameraOffset = direction * distance;
            cam.farClipPlane = Mathf.Max(1000f, distance + reach + 1f);
        }
        cam.transform.position = center + cameraOffset;
        // A fixed up vector keeps plan-view X right and Z up, even directly overhead.
        cam.transform.LookAt(center, top ? Vector3.forward : Vector3.up);
        if (previewRoomShell != null) previewRoomShell.UpdateCutaway(cameraOffset, top);
        cam.orthographic = true;
        if (fitPlan) {
            float halfWidth = ProjectedHalfExtent(planExtents, cam.transform.right);
            float halfHeight = ProjectedHalfExtent(planExtents, cam.transform.up);
            cam.orthographicSize = Mathf.Max(halfHeight, halfWidth / cam.aspect) * 1.08f / previewZoom;
        } else {
            cam.orthographicSize = (manual && !top ? Mathf.Max(span * .8f, data.h * .65f) : span * .8f) / previewZoom;
        }
        cam.rect = new Rect(0, 0, 1, 1);
        RefreshPreviewTools();
    }
    static float ProjectedHalfExtent(Vector3 extents, Vector3 axis) =>
        Mathf.Abs(axis.x) * extents.x + Mathf.Abs(axis.y) * extents.y + Mathf.Abs(axis.z) * extents.z;

    void RefreshPreviewTools()
    {
        orbitToggle?.EnableInClassList("selected", orbitMode);
        if (previewZoomLabel != null) previewZoomLabel.text = Mathf.RoundToInt(previewZoom * 100) + "%";
        bool canRotate = SelectedFurniture != null && !SelectedFurniture.removed;
        rotateLeft?.SetEnabled(canRotate); rotateRight?.SetEnabled(canRotate);
    }
    void RefreshPlacementHint()
    {
        if (!EditableRoomPreview || previewHint == null) return;
        int count = outsidePreviewFurniture.Count;
        previewHint.EnableInClassList("outside-room", blockedDrag || count > 0);
        if (blockedDrag) previewHint.text = "다른 가구와 겹칩니다 · 여기서 놓으면 원래 자리로 돌아갑니다";
        else if (count > 0) previewHint.text = $"방 밖의 가구 {count}개 · 안으로 옮겨 주세요";
        else if (screen == 4 && !top && orbitMode) previewHint.text = "드래그로 방 둘러보기 · 가구를 옮기려면 보기 옵션에서 방 회전을 끄세요";
        else previewHint.text = top ? "가구를 끌어 이동 · 빈 곳을 끌어 화면 이동" : "가구를 끌어 이동 · 빈 곳을 끌어 방 회전";
    }
    void ZoomPreview(float factor, Vector2? anchor = null)
    {
        if (!EditableRoomPreview || previewPointer >= 0) return;
        Vector3 before = default;
        bool anchored = anchor.HasValue && PreviewFloor(anchor.Value, out before);
        previewZoom = Mathf.Clamp(previewZoom * factor, .5f, 6);
        UpdatePreviewCamera();
        if (anchored && PreviewFloor(anchor.Value, out var after)) { previewPan += before - after; UpdatePreviewCamera(); }
    }
    void ResetPreviewFraming()
    {
        previewZoom = 1;
        previewPan = Vector3.zero;
        previewOrbit = Vector2.zero;
        orbitMode = false;
    }

    void ResetPreviewView() {
        EndPreviewGesture();
        ResetPreviewFraming();
        UpdatePreviewCamera(); RefreshPlacementHint();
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
        return PreviewRay(panelPosition, out var ray) ? FurnitureAlongRay(ray) : -1;
    }
    int FurnitureAlongRay(Ray ray)
    {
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
        if (!EditableRoomPreview || previewPointer >= 0 || e.button < 0 || e.button > 2) return;
        bool pan = e.button == 2;
        bool forceOrbit = !pan && !top && orbitMode && screen == 4;
        int hit = pan || forceOrbit ? -1 : PickFurniture(e.position);
        if (top && hit < 0 && e.button == 1) return;
        bool orbit = !pan && !top && hit < 0;
        Vector3 point = default;
        if (!orbit && !PreviewFloor(e.position, out point)) return;
        if (orbit) {
            previewGesture = PreviewGesture.Orbit;
        } else if (hit >= 0) {
            if (hit != selected) SelectPlacedFurniture(hit);
            gestureFurniture = SelectedFurniture; gestureModel = ModelFor(gestureFurniture);
            gestureStartPosition = new Vector2(gestureFurniture.x, gestureFurniture.z);
            gestureStartYaw = gestureFurniture.yaw;
            previewGesture = e.button == 1 ? PreviewGesture.Rotate : PreviewGesture.Move;
        } else { gestureFurniture = null; gestureModel = null; previewGesture = PreviewGesture.Pan; }
        gestureFloorAnchor = point; gestureStartPan = previewPan; gestureStartMouse = e.position;
        gestureStartOrbit = previewOrbit;
        gestureStarted = false; gestureWasDirty = dirty;
        previewPointer = e.pointerId;
        preview.Focus(); preview.CapturePointer(e.pointerId); e.StopPropagation();
    }
    void PreviewPointerMove(PointerMoveEvent e)
    {
        if (e.pointerId != previewPointer || previewGesture == PreviewGesture.None) return;
        // ScrollView also listens on its captured child. A room drag owns this pointer.
        e.StopImmediatePropagation();
        Vector2 delta = (Vector2)e.position - gestureStartMouse;
        if (!gestureStarted && delta.sqrMagnitude < 9) return;
        gestureStarted = true;
        if (previewGesture == PreviewGesture.Orbit) {
            var viewport = preview.contentRect;
            if (viewport.width < 1 || viewport.height < 1) return;
            previewOrbit.x = Mathf.Repeat(gestureStartOrbit.x + delta.x / viewport.width * 360f, 360f);
            previewOrbit.y = gestureStartOrbit.y + delta.y / viewport.height * 90f;
            UpdatePreviewCamera();
        } else if (previewGesture == PreviewGesture.Pan) {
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
    }
    void EndPreviewGesture()
    {
        if (blockedDrag) {
            RestoreGestureStart();
            PlacementNotice("다른 가구와 겹쳐 원래 배치로 돌아갔습니다.");
        }
        int pointer = previewPointer;
        previewPointer = -1; previewGesture = PreviewGesture.None; gestureFurniture = null; gestureModel = null;
        if (pointer >= 0 && preview != null && preview.HasPointerCapture(pointer)) preview.ReleasePointer(pointer);
    }
    void CancelPreviewGesture()
    {
        if (previewPointer < 0) return;
        if (gestureFurniture != null) RestoreGestureStart();
        previewPan = gestureStartPan; previewOrbit = gestureStartOrbit; dirty = gestureWasDirty;
        EndPreviewGesture(); UpdatePreviewCamera();
    }
    bool CancelPreviewOnBack()
    {
        // The Input System back action and UI Toolkit key event can report the same Esc.
        if (previewPointer < 0) return previewEscapeFrame == Time.frameCount;
        previewEscapeFrame = Time.frameCount;
        CancelPreviewGesture();
        return true;
    }
    void RestoreGestureStart()
    {
        bool wasBlocked = blockedDrag;
        blockedDrag = false;
        gestureFurniture.x = gestureStartPosition.x;
        gestureFurniture.z = gestureStartPosition.y;
        gestureFurniture.yaw = gestureStartYaw;
        if (gestureModel != null) RefreshPoseModel(gestureFurniture, gestureModel, wasBlocked);
        dirty = gestureWasDirty;
    }

    void OnApplicationFocus(bool focused) { if (!focused) EndPreviewGesture(); }

    bool FurnitureWarning(FurnitureData item) => outsidePreviewFurniture.Contains(item) ||
        (blockedDrag && item == gestureFurniture) || (item == arDraggedItem && arDragIssue != null);

    Color FurnitureTint(FurnitureData item) => FurnitureWarning(item)
        ? new Color(.95f, .075f, .095f) : new Color(.55f, .57f, .53f);

    void RefreshFurnitureTint(FurnitureData item, Transform model)
    {
        var color = FurnitureTint(item);
        bool warning = FurnitureWarning(item);
        foreach (var renderer in model.GetComponentsInChildren<Renderer>())
            FurnitureVisualMeshes.RefreshSurface(renderer, color, warning);
    }
    void RefreshEditorSelection()
    {
        // Keep the preview element and pointer capture alive; only rebuild the controls.
        if (screen == FurniturePrecisionScreen) { Draw(); return; }
        for (int m = 0; m < models.Count; m++)
            RefreshFurnitureTint(data.furniture[modelIndices[m]], models[m].transform);
        if (screen == 3) UpdateCatalogSelection();
        else { body.Clear(); footer.Clear(); EditorForm(); }
        RefreshPreviewTools();
    }
    void RotateSelected(float degrees)
    {
        if ((!EditableRoomPreview && screen != FurniturePrecisionScreen) || previewPointer >= 0 ||
            SelectedFurniture == null || SelectedFurniture.removed) return;
        var f = SelectedFurniture;
        ApplyFurniturePose(f, ModelFor(f), f.x, f.z, f.yaw + degrees);
    }
    void ApplyFurniturePose(FurnitureData f, Transform model, float x, float z, float yaw)
    {
        if (model == null || float.IsNaN(x) || float.IsNaN(z) || float.IsNaN(yaw) ||
            float.IsInfinity(x) || float.IsInfinity(z) || float.IsInfinity(yaw)) return;
        yaw = Mathf.Repeat(yaw, 360);
        var footprint = new PlacementFootprint(x, z, yaw, f.w, f.d);
        var other = OverlappingNeighbor(f, footprint);
        if (other != null) {
            if (f == gestureFurniture && previewPointer >= 0) {
                // Only the displayed model enters the occupied area. The data used
                // by save, AR and other editors always retains an accepted pose.
                model.SetLocalPositionAndRotation(new Vector3(x, 0, z), Quaternion.Euler(0, yaw, 0));
                if (!blockedDrag) {
                    blockedDrag = true;
                    RefreshFurnitureTint(f, model);
                    RefreshPlacementHint();
                }
            } else {
                PlacementNotice(other.name + " 가구와 겹칩니다. 위치나 방향을 바꿔 주세요.");
                SyncPoseFields();
            }
            return;
        }
        bool changed = Mathf.Abs(f.x - x) >= .00001f || Mathf.Abs(f.z - z) >= .00001f ||
            Mathf.Abs(Mathf.DeltaAngle(f.yaw, yaw)) >= .00001f;
        if (!changed && !blockedDrag) return;
        bool wasBlocked = blockedDrag;
        blockedDrag = false;
        if (changed) {
            f.x = x; f.z = z; f.yaw = yaw;
            dirty = true;
        }
        RefreshPoseModel(f, model, wasBlocked);
    }

    void RefreshPoseModel(FurnitureData f, Transform model, bool wasBlocked)
    {
        model.SetLocalPositionAndRotation(new Vector3(f.x, 0, f.z), Quaternion.Euler(0, f.yaw, 0));
        bool boundaryChanged = FurnitureInsideRoom(f) ? outsidePreviewFurniture.Remove(f) : outsidePreviewFurniture.Add(f);
        if (wasBlocked || boundaryChanged) {
            RefreshFurnitureTint(f, model);
            RefreshPlacementHint();
        }
        SyncPoseFields();
        if (screen == 4) body?.Q<RoomDiagram>()?.MarkDirtyRepaint();
    }
    void SyncPoseFields()
    {
        var f = SelectedFurniture;
        if (f == null || screen != FurniturePrecisionScreen) return;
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
            if ((screen == 4 || screen == FurniturePrecisionScreen) && !f.removed && previewPointer < 0)
                ApplyFurniturePose(f, ModelFor(f), f.x, f.z, e.newValue);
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
