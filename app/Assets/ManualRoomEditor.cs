using System;
using UnityEngine;
using UnityEngine.UIElements;

// Manual room setup shares its measured outline with the placement editor.
public partial class RoomPrototype
{
    int manualWall = -1, manualOpening = -1;
    RoomData manualEditingRoom;

    void BeginManualPage()
    {
        var style = Resources.Load<StyleSheet>("ManualRoomEditor");
        if (style != null && !root.styleSheets.Contains(style)) root.styleSheets.Add(style);
        if (!ReferenceEquals(manualEditingRoom, data)) {
            manualWall = -1;
            manualOpening = -1;
            manualEditingRoom = data;
        }
        ManualRoomGeometry.Ensure(data);
    }

    void ManualShapeUI()
    {
        BeginManualPage();
        Label(body, "실제 방과 비슷한 모양을 고르세요.", "manual-instruction");
        var grid = Box(body, "manual-shape-grid");
        var tiles = new Button[ManualRoomGeometry.PresetIds.Length];
        for (int i = 0; i < tiles.Length; i++) {
            string id = ManualRoomGeometry.PresetIds[i];
            string title = ManualRoomGeometry.PresetLabels[i];
            var tile = new Button(() => {
                if (id == ManualRoomGeometry.PresetId(data)) return;
                if (!ManualRoomGeometry.SetPreset(data, id)) {
                    message = "문이나 창문이 들어갈 벽이 부족합니다. 개수를 줄이거나 방을 넓혀 주세요.";
                    return;
                }
                dirty = true;
                manualWall = -1;
                manualOpening = -1;
                foreach (var other in tiles) other.EnableInClassList("chosen", other.name == "manual-shape-" + id);
            }) { name = "manual-shape-" + id, text = title, tooltip = title };
            tile.AddToClassList("manual-shape");
            tile.EnableInClassList("chosen", id == ManualRoomGeometry.PresetId(data));
            var icon = new VisualElement { pickingMode = PickingMode.Ignore };
            icon.AddToClassList("manual-shape-icon");
            var outline = ManualRoomGeometry.PresetPoints(id);
            icon.generateVisualContent += c => ManualRoomCanvas.DrawIcon(c, icon.contentRect, outline);
            tile.Add(icon); grid.Add(tile);
            tiles[i] = tile;
        }
        Action(footer, "방 크기 조정", () => Go(15), "primary").name = "manual-shape-next";
    }

    void ManualDimensionsUI()
    {
        BeginManualPage();
        Label(body, "벽을 잡아 끌거나 실측 치수를 입력하세요.", "manual-instruction");
        ManualRoomCanvas canvas = null;
        FloatField width = null, depth = null, height = null;
        Label readout = null, feedback = null;
        void Refresh()
        {
            width?.SetValueWithoutNotify(ToCentimetres(data.w));
            depth?.SetValueWithoutNotify(ToCentimetres(data.d));
            height?.SetValueWithoutNotify(ToCentimetres(data.h));
            var vertices = ManualRoomGeometry.Points(data);
            if (manualWall >= vertices.Length) manualWall = -1;
            if (readout != null) readout.text = manualWall < 0
                ? $"전체 {ToCentimetres(data.w):0.#} × {ToCentimetres(data.d):0.#} cm"
                : $"선택한 벽  {ToCentimetres(Vector2.Distance(vertices[manualWall], vertices[(manualWall + 1) % vertices.Length])):0.#} cm";
            canvas?.RefreshPlan();
        }
        canvas = new ManualRoomCanvas(data, false,
            () => manualWall, () => -1,
            wall => { manualWall = wall; Refresh(); }, _ => { },
            () => { dirty = true; Refresh(); },
            text => ManualFeedback(feedback, text));
        body.Add(canvas);
        readout = Label(body, "", "manual-readout");
        feedback = Label(body, "", "manual-feedback");
        ManualFeedback(feedback, "");
        var row = Box(body, "manual-measures");
        void Resize(float w, float d, float h)
        {
            if (ManualRoomGeometry.Resize(data, w, d, h)) {
                dirty = true; ManualFeedback(feedback, "");
            } else ManualFeedback(feedback, "방 크기와 문·창문이 벽에 들어가는지 확인해 주세요.");
            Refresh();
        }
        width = ManualMeasure(row, "너비 (cm)", "manual-room-width", data.w, m => Resize(m, data.d, data.h));
        depth = ManualMeasure(row, "깊이 (cm)", "manual-room-depth", data.d, m => Resize(data.w, m, data.h));
        height = ManualMeasure(row, "천장 높이 (cm)", "manual-room-height", data.h, m => Resize(data.w, data.d, m));
        var orientation = Box(body, "manual-open-tools");
        void ChangeDirection(Action<RoomData> transformRoom)
        {
            transformRoom(data); dirty = true; manualWall = -1;
            ManualFeedback(feedback, ""); Refresh();
        }
        Action(orientation, "90° 회전", () => ChangeDirection(ManualRoomGeometry.RotateRoom), "secondary").name = "manual-rotate-room";
        Action(orientation, "좌우 반전", () => ChangeDirection(ManualRoomGeometry.MirrorRoom), "secondary").name = "manual-mirror-room";
        Refresh();
        Action(footer, "문·창문 배치", () => Go(16), "primary").name = "manual-size-next";
    }

    void ManualOpeningsUI()
    {
        BeginManualPage();
        Label(body, "문과 창문을 추가하고, 누른 채 원하는 벽으로 옮기세요.", "manual-instruction");
        ManualRoomCanvas canvas = null;
        Label feedback = null, title = null;
        VisualElement details = null;
        Button remove = null;
        FloatField width = null, height = null, sill = null;
        var openings = ManualRoomGeometry.Openings(data);
        void Refresh()
        {
            if (manualOpening < 0 || manualOpening >= openings.Count) manualOpening = -1;
            bool selected = manualOpening >= 0;
            if (selected) manualWall = openings[manualOpening].wall;
            if (title != null) title.text = selected
                ? (openings[manualOpening].kind == "door" ? "선택한 문" : "선택한 창문") : $"문·창문 {openings.Count}개";
            if (details != null) details.style.display = selected ? DisplayStyle.Flex : DisplayStyle.None;
            if (remove != null) remove.style.display = selected ? DisplayStyle.Flex : DisplayStyle.None;
            if (selected && width != null) {
                var item = openings[manualOpening];
                width.SetValueWithoutNotify(ToCentimetres(item.width));
                height.SetValueWithoutNotify(ToCentimetres(item.height));
                sill.SetValueWithoutNotify(ToCentimetres(item.sill));
                sill.parent.style.display = item.kind == "window" ? DisplayStyle.Flex : DisplayStyle.None;
            }
            canvas?.RefreshPlan();
        }
        canvas = new ManualRoomCanvas(data, true,
            () => manualWall, () => manualOpening,
            wall => { manualWall = wall; manualOpening = -1; Refresh(); },
            index => { manualOpening = index; manualWall = openings[index].wall; Refresh(); },
            () => { dirty = true; Refresh(); },
            text => ManualFeedback(feedback, text));
        body.Add(canvas);
        void Add(string kind)
        {
            int added = ManualRoomGeometry.AddOpening(data, kind, manualWall);
            if (added < 0) {
                ManualFeedback(feedback, "이 벽에는 공간이 부족합니다. 다른 벽을 선택해 주세요."); return;
            }
            manualOpening = added; manualWall = openings[added].wall; dirty = true;
            ManualFeedback(feedback, ""); Refresh();
        }
        var tools = Box(body, "manual-open-tools");
        Action(tools, "문 추가", () => Add("door"), "secondary").name = "manual-add-door";
        Action(tools, "창문 추가", () => Add("window"), "secondary").name = "manual-add-window";
        feedback = Label(body, "", "manual-feedback");
        ManualFeedback(feedback, "");
        var bar = Box(body, "manual-detail-bar");
        title = Label(bar, "", "manual-readout");
        remove = Action(bar, "삭제", () => {
            if (manualOpening < 0) return;
            ManualRoomGeometry.RemoveOpening(data, manualOpening); manualOpening = -1;
            dirty = true; ManualFeedback(feedback, ""); Refresh();
        }, "manual-remove");
        remove.name = "manual-delete-opening";
        details = Box(body, "manual-measures");
        void Size(int field, float value)
        {
            if (manualOpening < 0) return;
            var item = openings[manualOpening];
            bool ok = ManualRoomGeometry.SetOpeningSize(data, manualOpening, field == 0 ? value : item.width,
                field == 1 ? value : item.height, field == 2 ? value : item.sill);
            if (ok) dirty = true;
            ManualFeedback(feedback, ok ? "" : "치수가 벽을 벗어나거나 다른 문·창문과 겹칩니다.");
            Refresh();
        }
        width = ManualMeasure(details, "폭 (cm)", "manual-opening-width", 0, m => Size(0, m));
        height = ManualMeasure(details, "높이 (cm)", "manual-opening-height", 0, m => Size(1, m));
        sill = ManualMeasure(details, "턱 높이 (cm)", "manual-opening-sill", 0, m => Size(2, m));
        Refresh();
        Action(footer, "설정 완료 · 3D 가구 배치", FinishManualRoom, "primary").name = "manual-finish";
    }

    static float ToCentimetres(float metres) => Mathf.Round(metres * 1000f) / 10f;

    FloatField ManualMeasure(VisualElement parent, string label, string fieldName, float metres, Action<float> changed)
    {
        var cell = Box(parent, "manual-measure");
        Label(cell, label, "field-label");
        var field = new FloatField { name = fieldName, isDelayed = true, formatString = "0.#", value = ToCentimetres(metres) };
        field.AddToClassList("input"); cell.Add(field);
        field.RegisterValueChangedCallback(e => {
            if (!float.IsFinite(e.newValue)) { field.SetValueWithoutNotify(e.previousValue); return; }
            changed(e.newValue * .01f);
        });
        return field;
    }

    static void ManualFeedback(Label label, string text)
    {
        if (label == null) return;
        label.text = text;
        label.style.display = string.IsNullOrEmpty(text) ? DisplayStyle.None : DisplayStyle.Flex;
    }
}
