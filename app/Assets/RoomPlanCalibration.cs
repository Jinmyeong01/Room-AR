using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

public partial class RoomPrototype
{
    // CubiCasa high_quality/1506, model.svg (hash recorded in Tools/floorplan-ai/tests/source.json).
    // Its OH living room is annotated as 5.94 m × 3.98 m. Its detected inside width is 643 px.
    const string SamplePlanHash = "14ca1e2d38b40ed7e164867b0936251ebd825708c3544d658ef42919bc026aa4";
    const float SampleLivingWidth = 5.94f;

    void ClearAnalyzedPlan()
    {
        ReleaseAnalyzedPlanAssets();
        data.floorplan = null;
        data.selectedPlanRoom = null;
        data.planScaleConfirmed = false;
        data.planWidthRoomId = null;
        data.bundledPlanReference = false;
    }

    void ApplyAnalyzedPlan(AnalyzedFloorplan result, bool bundledSample = false)
    {
        bool sameImage = data.floorplan != null &&
            string.Equals(data.floorplan.imageSha256, result.imageSha256, StringComparison.OrdinalIgnoreCase);
        if (sameImage) ReleaseAnalyzedPlanAssets();
        else ClearAnalyzedPlan();
        data.floorplan = result;
        if (Array.Find(result.rooms, r => r.id == data.selectedPlanRoom) == null)
            data.selectedPlanRoom = result.rooms[0].id;
        if (Array.Find(result.rooms, r => r.id == data.planWidthRoomId) == null)
            data.planWidthRoomId = null;
        data.bundledPlanReference |= bundledSample && result.imageSha256 == SamplePlanHash;
        if (data.roomInput == "plan") data.d = data.w * result.depth / result.width;
        dirty = true;
    }

    static Rect PlanReferenceBounds(AnalyzedFloorplan plan, PlanRegion room)
    {
        if (room == null) return new Rect(0, 0, plan.width, plan.depth);
        int left = plan.width, right = 0, bottom = plan.depth, top = 0;
        foreach (var rect in room.rectangles) {
            left = Mathf.Min(left, rect.x);
            right = Mathf.Max(right, rect.x + rect.w);
            bottom = Mathf.Min(bottom, rect.z);
            top = Mathf.Max(top, rect.z + rect.d);
        }
        return Rect.MinMaxRect(left, bottom, right, top);
    }

    static bool TryPlanSize(AnalyzedFloorplan plan, float spanPixels, float metres, out Vector2 size)
    {
        size = default;
        if (!(spanPixels > 0) || !(metres > 0)) return false;
        float width = metres * ((float)plan.width / spanPixels);
        size = new Vector2(width, width * plan.depth / plan.width);
        return size.x >= .5f && size.x <= 100 && size.y > 0 && !float.IsInfinity(size.y);
    }

    void CommitPlanSize(Vector2 size, float height, string referenceRoomId)
    {
        // Apply the correction once on confirmation. Each furniture footprint remains in real metres.
        if (data.planScaleConfirmed && Mathf.Approximately(data.w, size.x))
            size.x = data.w;
        if (data.w > 0 && size.x != data.w) {
            float ratio = size.x / data.w;
            foreach (var item in data.furniture) { item.x *= ratio; item.z *= ratio; }
        }
        dirty |= !data.planScaleConfirmed || data.w != size.x || data.d != size.y ||
                 data.h != height || data.planWidthRoomId != referenceRoomId;
        data.w = size.x;
        data.d = size.y;
        data.h = height;
        data.planWidthRoomId = referenceRoomId;
        data.planScaleConfirmed = true;
    }

    void PlanCalibrationForm()
    {
        var plan = data.floorplan;
        Label(body, "도면 축척 맞추기", "section-title");
        var sources = new List<string> { "도면 전체" };
        foreach (var r in plan.rooms) sources.Add(RoomDisplayName(r));
        int initial = Array.FindIndex(plan.rooms, r => r.id == data.planWidthRoomId) + 1;
        Label(body, "길이를 아는 공간", "field-label");
        var reference = new DropdownField(sources, initial) { name = "plan-calibration-reference" };
        reference.AddToClassList("input");
        body.Add(reference);
        PlanRegion Selected() => reference.index > 0 ? plan.rooms[reference.index - 1] : null;
        Rect spans = PlanReferenceBounds(plan, Selected());

        AddAnalysisPreview(body);
        var preview = body.Q<Image>("floorplan-analysis-preview");
        if (preview != null) AddReferenceLine(preview, plan, () => spans);
        var guidance = Label(body, "", "note");

        var living = plan.imageSha256 == SamplePlanHash ? Array.Find(plan.rooms, r => r.id == "room-3" && r.label == "거실") : null;
        float sampleWidth = living == null ? 0 : SampleLivingWidth * plan.width / PlanReferenceBounds(plan, living).width;
        float savedWidth = data.planScaleConfirmed ? data.w : data.bundledPlanReference ? sampleWidth : 0;
        if (living != null) Label(body, $"샘플 원도면의 거실 가로 5.94 m를 적용하면 전체 너비는 약 {sampleWidth:0.##} m입니다.", "meta");

        FloatField Dimension(string title, float value)
        {
            var wrapper = Box(body, "field");
            Label(wrapper, title, "field-label");
            // Empty zero section: a fresh upload starts with a blank width, never the manual room default.
            var field = new FloatField { name = title, formatString = "0.###;-0.###; ", isDelayed = false };
            field.SetValueWithoutNotify(value);
            field.AddToClassList("input");
            wrapper.Add(field);
            return field;
        }

        var length = Dimension("너비 (m)", initial == 0 ? savedWidth : savedWidth * spans.width / plan.width);
        var height = Dimension("높이 (m)", data.h);
        var dimensions = Label(body, "", "meta");
        dimensions.name = "plan-calibrated-size";
        var confirmed = new Toggle("입력한 너비를 실제 길이로 확인했습니다") { value = data.planScaleConfirmed };
        body.Add(confirmed);
        Action(body, "구성 방법 다시 선택", () => Go(10), "text-action");
        bool editingPlacement = screenHistory.Contains(4) || System.IO.File.Exists(PathName);
        var next = Action(footer, editingPlacement ? "배치에 적용" : "가구 등록으로", () => {
            if (!confirmed.value || !TryPlanSize(plan, spans.width, length.value, out var size) ||
                !(height.value >= .5f && height.value <= 10)) return;
            CommitPlanSize(size, height.value, Selected()?.id);
            ResetPlanPreviewOnEntry();
            if (editingPlacement) GoToPlacementAfterSetup();
            else Go(3);
        }, "primary");
        next.name = "plan-calibration-apply";

        void Refresh()
        {
            bool validWidth = TryPlanSize(plan, spans.width, length.value, out var size);
            bool validHeight = height.value >= .5f && height.value <= 10;
            confirmed.SetEnabled(validWidth && validHeight);
            next.SetEnabled(validWidth && validHeight && confirmed.value);
            guidance.text = Selected() == null ? "이미지 여백을 뺀 도면 전체의 가로 길이를 입력하세요." :
                "선택한 방의 왼쪽 안쪽 면부터 오른쪽 안쪽 면까지 가장 넓은 가로 길이를 입력하세요.";
            dimensions.text = !validWidth ? (length.value == 0 ? "가로 길이를 입력하면 전체 크기가 표시됩니다." :
                "전체 도면의 가로가 0.5~100 m가 되는 길이를 입력해 주세요.") :
                !validHeight ? "벽 높이는 0.5~10 m로 입력해 주세요." :
                $"도면 전체  {size.x:0.##} × {size.y:0.##} m  ·  벽 높이 {height.value:0.##} m";
        }

        void Edited() { confirmed.SetValueWithoutNotify(false); Refresh(); }
        length.RegisterValueChangedCallback(_ => Edited());
        height.RegisterValueChangedCallback(_ => Edited());
        confirmed.RegisterValueChangedCallback(_ => Refresh());
        reference.RegisterValueChangedCallback(_ => {
            spans = PlanReferenceBounds(plan, Selected());
            // A new reference needs its own measurement; do not reinterpret the last number.
            length.SetValueWithoutNotify(0);
            preview?.Q<VisualElement>("calibration-span")?.MarkDirtyRepaint();
            Edited();
        });
        Refresh();
    }

    static void AddReferenceLine(Image image, AnalyzedFloorplan plan, Func<Rect> reference)
    {
        var line = new VisualElement { name = "calibration-span", pickingMode = PickingMode.Ignore };
        line.style.position = Position.Absolute;
        line.style.left = line.style.right = line.style.top = line.style.bottom = 0;
        image.Add(line);
        line.generateVisualContent += context => {
            var frame = line.contentRect;
            float scale = Mathf.Min(frame.width / plan.width, frame.height / plan.depth);
            if (scale <= 0) return;
            var span = reference();
            var origin = frame.center - new Vector2(plan.width, plan.depth) * (scale / 2);
            float y = origin.y + (plan.depth - span.center.y) * scale;
            float left = Mathf.Clamp(origin.x + span.xMin * scale, frame.xMin + 2, frame.xMax - 2);
            float right = Mathf.Clamp(origin.x + span.xMax * scale, frame.xMin + 2, frame.xMax - 2);
            var pen = context.painter2D;
            void Rule(Color tint, float weight) {
                pen.strokeColor = tint;
                pen.lineWidth = weight;
                pen.BeginPath();
                pen.MoveTo(new Vector2(left, y - 6)); pen.LineTo(new Vector2(left, y + 6));
                pen.MoveTo(new Vector2(left, y)); pen.LineTo(new Vector2(right, y));
                pen.MoveTo(new Vector2(right, y - 6)); pen.LineTo(new Vector2(right, y + 6));
                pen.Stroke();
            }
            Rule(Color.white, 5);
            Rule(new Color(.03f, .39f, .31f), 2);
        };
    }
}
