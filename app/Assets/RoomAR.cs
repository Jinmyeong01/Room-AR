using UnityEngine;
using UnityEngine.UIElements;

public partial class RoomPrototype
{
    RoomARSession ar;
    VisualElement arViewport, arEditControls;
    Label arReadout;
    UnityEngine.UIElements.Button arMain;
    bool arEditExpanded;
    Camera screenCamera;
    bool ARLive => ar != null && ar.Live;
    bool ARCanEdit => ar != null && ar.CanEdit;

    void RequestAR()
    {
        // Explicit choice precedes both saving and requesting camera permission.
        Go(6);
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
        Label(header, screen == 6 ? "AR 준비" : screen == 7 ? "기준점 맞추기" : "AR 배치 확인", "title");
        status = Label(page, data.name + " · 저장본 v" + data.layoutRevision, "status ar-surface");
        notice = Label(page, "", "notice"); notice.style.display = DisplayStyle.None;
        if (ARLive) {
            header.AddToClassList("live-header"); status.style.display = DisplayStyle.None; arViewport = Box(page, "ar-viewport");
            var target = Label(arViewport, "+", "ar-target");
            target.pickingMode = PickingMode.Ignore;
            arReadout = Label(arViewport, "바닥 인식 중", "ar-readout");
            arViewport.RegisterCallback<GeometryChangedEvent>(_ => SetARTarget());
        } else { arViewport = null; arReadout = null; }
        var panel = new ScrollView(ScrollViewMode.Vertical); panel.AddToClassList("content-scroll");
        panel.AddToClassList(ARLive ? "ar-controls" : "ar-start"); page.Add(panel);
        body = panel.contentContainer; body.AddToClassList("content");
        footer = Box(page, "footer"); arMain = null; arEditControls = null;
        if (!ARLive) {
            body.Add(new RoomDiagram(data)); Label(body, "내 방에서 배치 확인", "hero-title");
            Text(ar.Status);
            Label(body, dirty ? "변경 사항을 저장한 뒤 카메라 권한을 요청합니다. 취소하려면 3D로 돌아가세요." : "저장한 배치안을 사용합니다. 카메라는 AR 시작을 누른 후에만 켜집니다.", "note");
            Label(body, "바닥이 잘 보이는 밝은 공간에서 시작하세요. 카메라 영상을 서버에 업로드하지 않습니다.", "meta");
            if (ar.PermissionDenied) Action(body, "앱 설정 열기", () => ar.OpenSettings(), "secondary");
            arMain = Action(footer, ar.Busy ? "AR 준비 중…" : dirty ? "저장하고 카메라 AR 시작" : "카메라 AR 시작", () => {
                if (ar.Busy) return;
                if ((dirty || !System.IO.File.Exists(PathName)) && !Save()) return;
                ar.Begin(data.w, data.d);
            }, "primary");
            arMain.SetEnabled(!ar.Busy);
        } else if (screen == 6) {
            Label(body, "바닥을 천천히 비춰 주세요", "scan-instruction"); if (!ar.Tracking) Text(ar.Status);
            arMain = Action(footer, "기준점 맞추기", () => { if (ar.Tracking && ar.FloorCount > 0) { ar.ResetAlignment(); Go(7); } }, "primary");
        } else if (screen == 7) {
            Label(body, ar.Aligned ? "방 외곽을 확인하세요" : ar.HasCorner ? "2. 깊이 방향 벽 지정" : "1. 기준 모서리 지정", "section-title");
            Text(ar.Status);
            if (!ar.HasCorner) Label(body, "방의 기준 모서리 바닥에 + 표시를 맞추세요. 이 점이 X=0, Z=0이 됩니다.", "meta");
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
            arMain = Action(footer, "AR 확인 완료 · 저장", SaveARResult, "primary");
        }
        Rebuild(); ApplySafeArea(); RefreshARUI();
    }
    void SaveARResult()
    {
        if (!ARCanEdit) { message = "추적 상태와 기준점을 다시 확인해 주세요."; return; }
        int oldAR = data.arRevision, oldLayout = data.layoutRevision;
        data.arRevision = dirty ? data.layoutRevision + 1 : data.layoutRevision;
        if (!Save()) { data.arRevision = oldAR; data.layoutRevision = oldLayout; return; }
        Go(9);
    }
    void SetARTarget()
    {
        if (arViewport == null || ar == null || root.layout.width <= 0) return;
        var p = arViewport.worldBound.center; float scale = Screen.width / root.layout.width;
        ar.TargetScreenPoint = new Vector2(p.x * scale, Screen.height - p.y * scale);
    }
    void RefreshARUI()
    {
        if (screen < 6 || screen > 8) return;
        SetARTarget();
        if (arReadout != null) arReadout.text = (ar.Tracking ? "추적 중" : "추적 준비 · 재인식 필요") + $" · 바닥 {ar.FloorCount} · 벽 {ar.WallCount}\n" + (ar.HasTarget ? "지정 가능한 바닥" : "+ 표시를 인식한 바닥에 맞추세요");
        if (arMain != null && ARLive) arMain.SetEnabled(!ar.Busy && (screen == 6 ? ar.Tracking && ar.FloorCount > 0 : screen == 7 ? ar.Aligned ? ARCanEdit : ar.Tracking && ar.HasTarget : ARCanEdit));
        arEditControls?.SetEnabled(ARCanEdit);
        if (screenCamera != null) screenCamera.enabled = !ARLive;
    }
}

