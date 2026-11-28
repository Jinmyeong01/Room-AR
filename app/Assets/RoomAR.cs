using UnityEngine;
using UnityEngine.UIElements;

public partial class RoomPrototype
{
    RoomARSession ar;
    VisualElement arViewport, arEditControls;
    Label arReadout;
    UnityEngine.UIElements.Button arMain, moveToTarget;
    bool arEditExpanded, singleFurnitureAR;
    float singleFurnitureYaw;
    bool ShowingSingleFurniture => singleFurnitureAR && screen == 6 && ARLive && !ar.IsRehearsal;
    Camera screenCamera;
    bool ARLive => ar != null && ar.Live;
    bool ARCanEdit => ar != null && ar.CanEdit;
    Vector2[] ManualARBoundary() => data.roomInput == "plan" || data.manualRoom == null ? null : ManualRoomGeometry.Points(data);

    void RequestAR() => Go(13);

    void ARModePicker()
    {
        int count = 0;
        foreach (var item in data.furniture) if (!item.removed) count++;
        if (count == 0) {
            Label(body, "도면에 가구를 추가하거나 숨긴 가구를 복원해 주세요.", "note");
            return;
        }
        int itemIndex = selected >= 0 && selected < data.furniture.Count && !data.furniture[selected].removed
            ? selected : data.furniture.FindIndex(item => !item.removed);
        Action(body, "가구 하나 AR", () => { selected = itemIndex; StartCameraView(true); }, "secondary");
        Label(body, data.furniture[itemIndex].name, "meta");
        Action(body, "배치 전체 AR", () => StartCameraView(false), "primary");
        Label(body, $"도면에 보이는 가구 {count}개의 크기, 간격과 방향을 유지합니다.", "meta");
    }

    void StartCameraView(bool single)
    {
        singleFurnitureAR = single;
        singleFurnitureYaw = 0;
        Go(6);
#if (UNITY_ANDROID || UNITY_IOS) && !UNITY_EDITOR
        ar.Begin(data.w, data.d, ManualARBoundary());
#endif
    }
    void ARChanged()
    {
        if (screen < 6 || screen > 8) return;
        if (screen == 8 && !ARCanEdit) { ReturnToARAlignment(); return; }
        Draw();
    }
    void ARScreen()
    {
        if (ar == null) { ar = gameObject.AddComponent<RoomARSession>(); ar.Changed = ARChanged; }
        root.Clear(); preview = null; previewImage = null;
        root.EnableInClassList("ar-mode", ARLive);
        page = Box(root, "page");
        var header = Box(page, "header ar-surface");
        NavigationButtons(header);
        Label(header, ar.IsRehearsal ? "AR 배치 연습 · 가상 바닥" : screen == 6 ? (singleFurnitureAR ? "가구 하나 AR" : "배치 전체 AR") : screen == 7 ? "기준점 맞추기" : "AR 배치 확인", "title");
        status = Label(page, data.name + " · 저장본 v" + data.layoutRevision, "status ar-surface");
        notice = Label(page, "", "notice"); notice.style.display = DisplayStyle.None;
        if (ARLive) {
            header.AddToClassList("live-header"); status.style.display = DisplayStyle.None; arViewport = Box(page, "ar-viewport");
            var target = Label(arViewport, "+", "ar-target");
            target.pickingMode = PickingMode.Ignore;
            if (ar.IsRehearsal) {
                target.style.display = DisplayStyle.None;
                arViewport.RegisterCallback<PointerDownEvent>(e => {
                    var screenPoint = PanelToScreen(e.position);
                    ar.AimRehearsal(screenPoint);
                    RefreshARUI();
                });
            }
            if (ShowingSingleFurniture) {
                arViewport.RegisterCallback<PointerDownEvent>(e => {
                    if (e.isPrimary && e.button == 0)
                        ar.PlaceSingleFurniture(PanelToScreen(e.position));
                });
            }
            arReadout = Label(arViewport, "바닥 인식 중", "ar-readout");
            arReadout.pickingMode = PickingMode.Ignore;
            arViewport.RegisterCallback<GeometryChangedEvent>(_ => SetARTarget());
        } else { arViewport = null; arReadout = null; }
        var panel = new ScrollView(ScrollViewMode.Vertical); panel.AddToClassList("content-scroll");
        panel.AddToClassList(ARLive ? "ar-controls" : "ar-start"); page.Add(panel);
        body = panel.contentContainer; body.AddToClassList("content");
        footer = Box(page, "footer"); arMain = null; moveToTarget = null; arEditControls = null;
        if (!ARLive) {
#if UNITY_EDITOR || UNITY_STANDALONE
            Label(body, "휴대폰 카메라로 보기", "hero-title");
            PhoneARHandoffUI();
            Action(body, "AR 배치 연습 시작", () => ar.BeginRehearsal(data.w, data.d, ManualARBoundary()), "secondary");
#else
            Text(ar.Status);
            Label(body, singleFurnitureAR ? "카메라가 열리면 이 가구를 놓을 바닥을 한 번 누르세요." : "카메라로 방 모서리와 깊이 방향을 차례로 지정하세요.", "note");
            Label(body, "바닥이 잘 보이는 밝은 공간에서 시작하세요. 카메라 영상을 서버에 업로드하지 않습니다.", "meta");
            if (ar.PermissionDenied) Action(body, "앱 설정 열기", () => ar.OpenSettings(), "secondary");
            arMain = Action(footer, ar.Busy ? "카메라 준비 중…" : "카메라 다시 시작", () => {
                if (ar.Busy) return;
                ar.Begin(data.w, data.d, ManualARBoundary());
            }, "primary");
            arMain.SetEnabled(!ar.Busy);
#endif
        } else if (ShowingSingleFurniture) {
            var item = data.furniture[selected];
            Label(body, item.name, "section-title");
            Label(body, $"폭 {item.w:0.##} · 깊이 {item.d:0.##} · 높이 {item.h:0.##} m", "meta");
            if (ar.HasCorner) {
                Action(body, "45° 회전", () => {
                    singleFurnitureYaw = Mathf.Repeat(singleFurnitureYaw + 45f, 360f);
                    Rebuild();
                }, "secondary");
            }
            arMain = Action(footer, ar.HasCorner ? "가운데 표시로 옮기기" : "가운데 표시에 놓기",
                () => ar.PlaceSingleFurniture(ar.TargetScreenPoint), "primary");
        } else if (screen == 6) {
            Label(body, ar.IsRehearsal ? "가상 바닥의 모서리와 깊이 방향을 확인하세요" : "바닥을 천천히 비춰 주세요", "scan-instruction"); if (!ar.Tracking) Text(ar.Status);
            arMain = Action(footer, "기준점 맞추기", () => { if (ar.Tracking && ar.FloorCount > 0) { ar.ResetAlignment(); Go(7); } }, "primary");
        } else if (screen == 7) {
            Label(body, ar.Aligned ? "방 외곽을 확인하세요" : ar.HasCorner ? "2. 깊이 방향 벽 지정" : "1. 기준 모서리 지정", "section-title");
            Text(ar.Status);
            if (!ar.HasCorner) Label(body, ar.IsRehearsal ? "가상 바닥을 클릭하거나 주황색 점을 기준 모서리로 선택하세요." : "평면도에서 가장 아래쪽 벽의 왼쪽 끝을 찾아, 실제 방의 같은 모서리 바닥에 + 표시를 맞추세요.", "meta");
            else if (!ar.Aligned) Label(body, "첫 점에서 평면도의 위쪽 방향으로 30cm 이상 떨어진 바닥을 지정하세요.", "meta");
            if (ar.HasCorner) Action(body, "기준점 다시 지정", () => ar.ResetAlignment(), "text-action");
            Action(body, "방 치수 수정", EditRoomSetup, "text-action");
            arMain = Action(footer, ar.Aligned ? "외곽 확인 · 가구 표시" : ar.HasCorner ? "깊이 방향 벽 지정" : "기준 모서리 지정", () => {
                if (ar.Aligned) { if (ARCanEdit) Go(8); }
                else if (ar.HasCorner) ar.ChooseDirection();
                else ar.ChooseCorner();
            }, "primary");
        } else {
            var choices = new ScrollView(ScrollViewMode.Horizontal); choices.AddToClassList("furniture-strip"); body.Add(choices);
            for (int i = 0; i < data.furniture.Count; i++) {
                int index = i; var item = data.furniture[i];
                Action(choices.contentContainer, item.name + (item.removed ? " · 제거 예정" : "") + (index == selected ? " · 선택됨" : ""), () => { selected = index; Draw(); }, index == selected ? "chip selected" : "chip");
            }
            if (data.furniture.Count > 0) {
                selected = Mathf.Clamp(selected, 0, data.furniture.Count - 1); var f = data.furniture[selected];
                Label(body, $"{f.w:0.##} × {f.d:0.##} × {f.h:0.##} m · 크기 고정", "meta");
                if (!f.removed) {
                    moveToTarget = Action(body, ar.IsRehearsal ? "선택한 바닥 위치로 이동" : "조준한 바닥 위치로 이동", MoveSelectedToARTarget, "secondary");
                    Action(body, "45° 회전", RotateSelectedInAR, "secondary");
                }
                Action(body, arEditExpanded ? "위치·회전 접기" : "위치·회전 수정", () => { arEditExpanded = !arEditExpanded; Draw(); }, "text-action");
                if (arEditExpanded && !f.removed) {
                    var destination = body; arEditControls = Box(body, "ar-edit"); body = arEditControls;
                    Number("가로 X (m)", f.x, v => f.x = v);
                    Number("세로 Z (m)", f.z, v => f.z = v);
                    Number("회전 (°)", f.yaw, v => f.yaw = v);
                    body = destination;
                }
            } else Text("등록한 가구가 없습니다. 3D 편집에서 가구를 추가해 주세요.");
            Label(body, "가림 처리를 적용하지 않습니다. 화면에서 겹쳐 보이는 것과 실제 충돌은 다릅니다.", "meta");
            Action(body, "기준점 다시 맞추기", () => { ar.ResetAlignment(); Go(7); }, "text-action");
            Action(body, "현재 배치 검토", () => { message = Review(); }, "text-action");
            arMain = ar.IsRehearsal
                ? Action(footer, "연습 배치 저장", () => { if (Save()) Go(9); }, "primary")
                : Action(footer, "AR 확인 완료 · 저장", SaveARResult, "primary");
        }
        Rebuild(); ApplySafeArea(); RefreshARUI();
    }
    void SaveARResult()
    {
        if (!ARCanEdit || ar.IsRehearsal) { message = "추적 상태와 기준점을 다시 확인해 주세요."; return; }
        int oldAR = data.arRevision, oldLayout = data.layoutRevision;
        data.arRevision = dirty ? data.layoutRevision + 1 : data.layoutRevision;
        if (!Save()) { data.arRevision = oldAR; data.layoutRevision = oldLayout; return; }
        Go(9);
    }
    void MoveSelectedToARTarget()
    {
        if (selected < 0 || selected >= data.furniture.Count || data.furniture[selected].removed) return;
        if (!ar.TryFloorTarget(out var position)) {
            message = "기준점과 같은 높이의 바닥을 선택하세요.";
            return;
        }
        data.furniture[selected].x = position.x;
        data.furniture[selected].z = position.y;
        dirty = true;
        Draw();
    }
    void RotateSelectedInAR()
    {
        if (!ARCanEdit || selected < 0 || selected >= data.furniture.Count || data.furniture[selected].removed) return;
        var item = data.furniture[selected];
        item.yaw = Mathf.Repeat(item.yaw + 45f, 360f);
        dirty = true;
        Draw();
    }
    Vector2 PanelToScreen(Vector2 point)
    {
        float scale = Screen.width / root.layout.width;
        return new Vector2(point.x * scale, Screen.height - point.y * scale);
    }
    void SetARTarget()
    {
        if (arViewport == null || ar == null || root.layout.width <= 0) return;
        var bounds = arViewport.worldBound;
        ar.TargetScreenPoint = PanelToScreen(bounds.center);
        if (ar.IsRehearsal && bounds.width > 0 && bounds.height > 0) {
            var origin = PanelToScreen(new Vector2(bounds.xMin, bounds.yMax));
            float scale = Screen.width / root.layout.width;
            ar.FrameRehearsal(new Rect(origin, bounds.size * scale));
        }
    }
    void RefreshARUI()
    {
        if (screen < 6 || screen > 8) return;
        SetARTarget();
        if (moveToTarget != null) moveToTarget.SetEnabled(ar.TryFloorTarget(out _));
        if (arReadout != null && ShowingSingleFurniture) arReadout.text = !ar.Tracking || ar.FloorCount == 0
            ? "방 바닥을 비추며 휴대폰을 천천히 움직여 주세요."
            : ar.PlacementFeedback ?? (ar.HasSingleAnchor ? "실제 크기 · 다른 바닥을 누르면 옮겨집니다." : "가구를 놓을 방 바닥을 누르세요.");
        else if (arReadout != null && ar.IsRehearsal) arReadout.text = ar.HasTarget ? "가상 바닥 · 주황색 점이 선택한 위치입니다" : "가상 바닥 안을 클릭하세요";
        else if (arReadout != null) arReadout.text = (ar.Tracking ? "추적 중" : "추적 준비 · 재인식 필요") + $" · 바닥 {ar.FloorCount} · 벽 {ar.WallCount}\n" + (ar.HasTarget ? "지정 가능한 바닥" : "+ 표시를 인식한 바닥에 맞추세요");
        if (arMain != null && ARLive) arMain.SetEnabled(!ar.Busy && (ShowingSingleFurniture ? ar.Tracking && ar.HasTarget : screen == 6 ? ar.Tracking && ar.FloorCount > 0 : screen == 7 ? ar.Aligned ? ARCanEdit : ar.Tracking && ar.HasTarget : ARCanEdit));
        arEditControls?.SetEnabled(ARCanEdit);
        if (screenCamera != null) screenCamera.enabled = !ARLive || ar.IsRehearsal;
    }
}

