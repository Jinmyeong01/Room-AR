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

    bool OnCameraScreen => screen >= 6 && screen <= 8;

#if (UNITY_ANDROID || UNITY_IOS) && !UNITY_EDITOR
    bool landscapeAR;
    bool? lastRequestedLandscape;

    void ApplyMobileAROrientation()
    {
        bool landscape = OnCameraScreen && landscapeAR;
        if (lastRequestedLandscape == landscape) return;
        lastRequestedLandscape = landscape;
        if (landscape) {
            Screen.autorotateToLandscapeLeft = true;
            Screen.autorotateToLandscapeRight = true;
            Screen.autorotateToPortrait = false;
            Screen.autorotateToPortraitUpsideDown = false;
            Screen.orientation = ScreenOrientation.AutoRotation;
        } else {
            Screen.autorotateToPortrait = true;
            Screen.orientation = ScreenOrientation.Portrait;
        }
    }
#endif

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
#if (UNITY_ANDROID || UNITY_IOS) && !UNITY_EDITOR
        Label(body, "카메라 화면 방향", "section-title");
        var orientations = Box(body, "segments");
        Action(orientations, "세로 보기", () => { landscapeAR = false; Draw(); }, landscapeAR ? "segment" : "segment selected");
        Action(orientations, "가로 보기", () => { landscapeAR = true; Draw(); }, landscapeAR ? "segment selected" : "segment");
#endif
        Action(body, "가구 하나 AR", () => { selected = itemIndex; StartCameraView(true); }, "secondary");
        Label(body, data.furniture[itemIndex].name, "meta");
        Action(body, "배치 전체 AR", () => StartCameraView(false), "primary");
        Label(body, $"도면에 보이는 가구 {count}개의 크기, 간격과 방향을 유지합니다.", "meta");
    }

    void StartCameraView(bool single)
    {
        if (!single && HasFurnitureOverlap()) {
            PlacementNotice("배치 편집에서 겹친 가구를 빈자리로 옮긴 뒤 전체 AR을 열어 주세요.");
            return;
        }
        singleFurnitureAR = single;
        singleFurnitureYaw = 0;
        Go(6);
#if (UNITY_ANDROID || UNITY_IOS) && !UNITY_EDITOR
        ar.Begin(data.w, data.d, ManualARBoundary(), singleFurnitureAR);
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
        root.EnableInClassList("ar-rehearsal", ARLive && ar.IsRehearsal);
        page = Box(root, "page");
        var header = Box(page, "header ar-surface");
        NavigationButtons(header);
        Label(header, ar.IsRehearsal ? "AR 연습 배치" : screen == 6 ? (singleFurnitureAR ? "가구 하나 AR" : "배치 전체 AR") : screen == 7 ? "기준점 맞추기" : "AR 배치 확인", "title");
#if (UNITY_ANDROID || UNITY_IOS) && !UNITY_EDITOR
        Button orientationButton = null;
        orientationButton = Action(header, landscapeAR ? "세로 보기" : "가로 보기", () => {
            landscapeAR = !landscapeAR;
            ApplyMobileAROrientation();
            orientationButton.text = landscapeAR ? "세로 보기" : "가로 보기";
        }, "nav");
#endif
        status = Label(page, "", "status ar-surface");
        status.style.display = DisplayStyle.None;
        notice = Label(page, "", "notice"); notice.style.display = DisplayStyle.None;
        var workspace = ARLive ? Box(page, "ar-workspace") : page;
        if (ARLive) {
            header.AddToClassList("live-header"); status.style.display = DisplayStyle.None; arViewport = Box(workspace, "ar-viewport");
            var target = Label(arViewport, "+", "ar-target");
            target.pickingMode = PickingMode.Ignore;
            CenteredSymbol(target, "plus", () => Color.white);
            if (ar.IsRehearsal) target.style.display = DisplayStyle.None;
            if (screen == 8 && ARCanEdit) BindARFurnitureDrag(arViewport);
            else if (ar.IsRehearsal) {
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
        panel.AddToClassList(ARLive ? "ar-controls" : "ar-start"); workspace.Add(panel);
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
                ar.Begin(data.w, data.d, ManualARBoundary(), singleFurnitureAR);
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
            Label(body, ar.Aligned ? "방 외곽을 확인하세요" : ar.NeedsFloorReference ? "바닥 높이 확인" : ar.HasCorner ? "깊이 방향 벽 지정" : "기준 모서리 지정", "section-title");
            Text(ar.Status);
            if (ar.NeedsFloorReference) Label(body, "침대 옆 통로나 문 앞처럼 바닥재가 보이는 곳에 + 표시를 맞춘 뒤 높이를 확인하세요.", "meta");
            else if (!ar.HasCorner) Label(body, ar.IsRehearsal ? "가상 바닥을 클릭하거나 주황색 점을 기준 모서리로 선택하세요." : "평면도에서 가장 아래쪽 벽의 왼쪽 끝을 찾아, 실제 방의 같은 모서리 바닥에 + 표시를 맞추세요.", "meta");
            else if (!ar.Aligned) Label(body, "첫 점에서 평면도의 위쪽 방향으로 30cm 이상 떨어진 바닥을 지정하세요.", "meta");
            if (!ar.NeedsFloorReference && (ar.HasCorner || !ar.IsRehearsal)) Action(body, ar.IsRehearsal ? "기준점 다시 지정" : "바닥부터 다시 맞추기", () => ar.ResetAlignment(), "text-action");
            Action(body, "방 치수 수정", EditRoomSetup, "text-action");
            arMain = Action(footer, ar.Aligned ? "외곽 확인 · 가구 표시" : ar.NeedsFloorReference ? "이곳을 바닥으로 확인" : ar.HasCorner ? "깊이 방향 벽 지정" : "기준 모서리 지정", () => {
                if (ar.Aligned) { if (ARCanEdit) Go(8); }
                else if (ar.NeedsFloorReference) ar.ConfirmFloorReference();
                else if (ar.HasCorner) ar.ChooseDirection();
                else ar.ChooseCorner();
            }, "primary");
        } else {
            ARPlacementControls();
        }
        Rebuild(); ApplySafeArea(); RefreshARUI();
    }
    void ARPlacementControls()
    {
        DrawFurnitureChoices(true);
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
                NumberField("가로 X (m)", f.x, v => SetARFurniturePose(f, v, f.z, f.yaw));
                NumberField("세로 Z (m)", f.z, v => SetARFurniturePose(f, f.x, v, f.yaw));
                NumberField("회전 (°)", f.yaw, v => SetARFurniturePose(f, f.x, f.z, v));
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
        var item = data.furniture[selected];
        if (!SetARFurniturePose(item, position.x, position.y, item.yaw)) return;
        dirty = true;
        Draw();
    }
    void RotateSelectedInAR()
    {
        if (!ARCanEdit || selected < 0 || selected >= data.furniture.Count || data.furniture[selected].removed) return;
        var item = data.furniture[selected];
        if (!SetARFurniturePose(item, item.x, item.z, Mathf.Repeat(item.yaw + 45f, 360f))) return;
        dirty = true;
        Draw();
    }
    Vector2 ARViewportPoint(Vector2 panelPoint)
    {
        // The device camera fills the display behind the UI. The rehearsal camera
        // renders only inside its panel. Input always uses the visible camera's own rectangle.
        var view = ar.IsRehearsal ? arViewport.worldBound : root.worldBound;
        return new Vector2((panelPoint.x - view.xMin) / view.width, (view.yMax - panelPoint.y) / view.height);
    }

    Vector2 PanelToScreen(Vector2 point)
    {
        var cameraPixels = ar.Camera.pixelRect;
        return cameraPixels.min + Vector2.Scale(ARViewportPoint(point), cameraPixels.size);
    }

    void SetARTarget()
    {
        if (arViewport == null || ar?.Camera == null || root.panel == null) return;
        var bounds = arViewport.worldBound;
        if (bounds.width <= 0 || bounds.height <= 0) return;
        if (ar.IsRehearsal) {
            // The runtime panel provides its actual display scale even when an Editor
            // callback runs from a window whose Screen dimensions differ from Game view.
            float unitsPerPixel = RuntimePanelUtils.ScreenToPanel(root.panel, Vector2.right).x
                                  - RuntimePanelUtils.ScreenToPanel(root.panel, Vector2.zero).x;
            if (!(unitsPerPixel > 0)) return;
            var fullPanel = root.worldBound;
            var origin = new Vector2(bounds.xMin - fullPanel.xMin, fullPanel.yMax - bounds.yMax) / unitsPerPixel;
            ar.FrameRehearsal(new Rect(origin, bounds.size / unitsPerPixel));
        }
        ar.TargetScreenPoint = PanelToScreen(bounds.center);
    }
    void RefreshARUI()
    {
        if (screen < 6 || screen > 8) return;
        SetARTarget();
        if (moveToTarget != null) moveToTarget.SetEnabled(ar.TryFloorTarget(out _));
        if (arReadout != null && ShowingSingleFurniture) arReadout.text = !ar.Tracking || ar.FloorCount == 0
            ? "방 바닥을 비추며 휴대폰을 천천히 움직여 주세요."
            : ar.PlacementFeedback ?? (ar.HasSingleAnchor ? "실제 크기 · 다른 바닥을 누르면 옮겨집니다." : "가구를 놓을 방 바닥을 누르세요.");
        else if (arReadout != null && screen == 8 && ARCanEdit)
            arReadout.text = arDragIssue ?? (arDraggedItem != null ? arDraggedItem.name + " 이동 중" : "가구를 눌러 선택하고 끌어 옮기세요.");
        else if (arReadout != null && ar.IsRehearsal) arReadout.text = ar.HasTarget ? "가상 바닥 · 주황색 점이 선택한 위치입니다" : "가상 바닥 안을 클릭하세요";
        else if (arReadout != null) arReadout.text = (ar.Tracking ? "추적 중" : "추적 준비 · 재인식 필요") + $" · 바닥 후보 {ar.FloorCount} · 벽 {ar.WallCount}\n" + (ar.HasTarget ? (ar.NeedsFloorReference ? "+ 아래에 실제 바닥재가 보이는지 확인하세요" : "지정 가능한 바닥") : "가구 옆에 보이는 바닥을 비춰 주세요");
        if (arMain != null && ARLive) arMain.SetEnabled(!ar.Busy && (ShowingSingleFurniture ? ar.Tracking && ar.HasTarget : screen == 6 ? ar.Tracking && ar.FloorCount > 0 : screen == 7 ? ar.Aligned ? ARCanEdit : ar.Tracking && ar.HasTarget : ARCanEdit));
        arEditControls?.SetEnabled(ARCanEdit);
        if (screenCamera != null) screenCamera.enabled = !ARLive || ar.IsRehearsal;
    }
}

