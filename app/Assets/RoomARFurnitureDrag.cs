using UnityEngine;
using UnityEngine.UIElements;

public partial class RoomPrototype
{
    int arDragPointer = -1;
    Vector2 arDragStart, arDragBaseOffset;
    bool arDragMoved;
    FurnitureData arDraggedItem;
    Transform arDraggedModel;
    string arDragIssue;
    readonly FurnitureData arBoundsProbe = new();

    string ARPlacementIssue(FurnitureData item, float x, float z, float yaw)
    {
        if (!ARCanEdit) return "추적 상태와 기준점을 다시 확인해 주세요.";
        if (!float.IsFinite(x) || !float.IsFinite(z) || !float.IsFinite(yaw))
            return "방 안의 바닥 위치와 회전각을 입력해 주세요.";
        arBoundsProbe.w = item.w; arBoundsProbe.d = item.d;
        arBoundsProbe.x = x; arBoundsProbe.z = z; arBoundsProbe.yaw = yaw;
        if (!FurnitureInsideRoom(arBoundsProbe)) return "가구 전체가 방 바닥 안에 들어오도록 옮겨 주세요.";
        var other = OverlappingNeighbor(item, new PlacementFootprint(x, z, yaw, item.w, item.d));
        return other == null ? null : other.name + " 가구와 겹칩니다. 빈자리에 놓아 주세요.";
    }

    bool SetARFurniturePose(FurnitureData item, float x, float z, float yaw)
    {
        var issue = ARPlacementIssue(item, x, z, yaw);
        if (issue != null) { PlacementNotice(issue); return false; }
        item.x = x; item.z = z; item.yaw = yaw;
        return true;
    }

    void BindARFurnitureDrag(VisualElement viewport)
    {
        viewport.RegisterCallback<PointerDownEvent>(e => {
            if (!e.isPrimary || e.button != 0 || arDragPointer >= 0 || !ARCanEdit) return;
            var viewportPoint = ARViewportPoint(e.position);
            var ray = ar.Camera.ViewportPointToRay(viewportPoint);
            int hit = FurnitureAlongRay(ray);
            if (hit < 0) {
                if (ar.IsRehearsal) { ar.AimRehearsal(PanelToScreen(e.position)); RefreshARUI(); }
                return;
            }
            bool selectionChanged = hit != selected;
            selected = hit;
            arDraggedItem = data.furniture[hit];
            arDraggedModel = ModelFor(arDraggedItem);
            arDragPointer = e.pointerId;
            arDragStart = e.position;
            // Move the base by the finger displacement, even when the user grabbed a tall backrest.
            arDragBaseOffset = (Vector2)ar.Camera.WorldToViewportPoint(arDraggedModel.position) - viewportPoint;
            viewport.CapturePointer(e.pointerId);
            if (selectionChanged) {
                for (int i = 0; i < models.Count; ++i)
                    RefreshFurnitureTint(data.furniture[modelIndices[i]], models[i].transform);
                body.Clear(); footer.Clear(); arEditControls = null; moveToTarget = null;
                ARPlacementControls();
            }
            RefreshARUI();
            e.StopPropagation();
        });
        viewport.RegisterCallback<PointerMoveEvent>(e => {
            if (e.pointerId != arDragPointer) return;
            UpdateARFurnitureDrag(e.position);
            e.StopPropagation();
        });
        viewport.RegisterCallback<PointerUpEvent>(e => {
            if (e.pointerId != arDragPointer || e.button != 0) return;
            UpdateARFurnitureDrag(e.position);
            if (arDragMoved) {
                var pos = arDraggedModel.localPosition;
                if (arDragIssue != null) PlacementNotice(arDragIssue);
                else if (SetARFurniturePose(arDraggedItem, pos.x, pos.z, arDraggedItem.yaw)) dirty = true;
            }
            EndARFurnitureDrag(viewport);
            if (arEditExpanded && SelectedFurniture != null) {
                body.Q<FloatField>("가로 X (m)")?.SetValueWithoutNotify(SelectedFurniture.x);
                body.Q<FloatField>("세로 Z (m)")?.SetValueWithoutNotify(SelectedFurniture.z);
            }
            RefreshARUI();
            e.StopPropagation();
        });
        viewport.RegisterCallback<PointerCancelEvent>(e => { if (e.pointerId == arDragPointer) EndARFurnitureDrag(viewport); });
        viewport.RegisterCallback<PointerCaptureOutEvent>(e => { if (e.pointerId == arDragPointer) EndARFurnitureDrag(viewport); });
        viewport.RegisterCallback<DetachFromPanelEvent>(_ => EndARFurnitureDrag(viewport));
    }

    void UpdateARFurnitureDrag(Vector2 point)
    {
        if (!arDragMoved && (point - arDragStart).sqrMagnitude < 9) return;
        arDragMoved = true;
        bool wasInvalid = arDragIssue != null;
        if (!ARCanEdit || !arViewport.worldBound.Contains(point)) {
            arDragIssue = "카메라 화면 안의 바닥에 놓아 주세요.";
        } else {
            var ray = ar.Camera.ViewportPointToRay(ARViewportPoint(point) + arDragBaseOffset);
            var floor = new Plane(ar.Placement.up, ar.Placement.position);
            if (floor.Raycast(ray, out float distance)) {
                var local = ar.Placement.InverseTransformPoint(ray.GetPoint(distance));
                arDragIssue = ARPlacementIssue(arDraggedItem, local.x, local.z, arDraggedItem.yaw);
                arDraggedModel.localPosition = new Vector3(local.x, 0, local.z);
            } else arDragIssue = "휴대폰을 방 바닥으로 향한 뒤 다시 옮겨 주세요.";
        }
        if (wasInvalid != (arDragIssue != null)) RefreshFurnitureTint(arDraggedItem, arDraggedModel);
        RefreshARUI();
    }

    void EndARFurnitureDrag(VisualElement viewport)
    {
        if (arDragPointer < 0) return;
        int pointer = arDragPointer;
        arDragPointer = -1; arDragMoved = false; arDragIssue = null;
        if (arDraggedModel != null) {
            arDraggedModel.localPosition = new Vector3(arDraggedItem.x, 0, arDraggedItem.z);
            RefreshFurnitureTint(arDraggedItem, arDraggedModel);
        }
        arDraggedItem = null; arDraggedModel = null;
        if (viewport.HasPointerCapture(pointer)) viewport.ReleasePointer(pointer);
    }
}
