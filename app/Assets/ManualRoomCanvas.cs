using System;
using UnityEngine;
using UnityEngine.UIElements;

// Metre-space plan. Lock the view for the duration of a drag so refitting cannot move the handle under the finger.
sealed class ManualRoomCanvas : VisualElement
{
    readonly RoomData room;
    readonly bool editOpenings;
    readonly Func<int> selectedWall, selectedOpening;
    readonly Action<int> selectWall, selectOpening;
    readonly Action changed;
    readonly Action<string> feedback;
    readonly Label widthLabel, depthLabel;
    int pointer = -1, wall = -1, opening = -1;
    Vector2 origin, lastPointer, grabOffset;
    float scale;
    static readonly Color Ink = new Color32(44, 76, 63, 255);
    static readonly Color Green = new Color32(20, 114, 80, 255);
    static readonly Color Floor = new Color32(236, 224, 197, 255);
    static readonly Color Door = new Color32(147, 86, 45, 255);
    static readonly Color Window = new Color32(36, 117, 142, 255);
    static readonly Color Guide = new Color32(165, 184, 171, 255);

    public ManualRoomCanvas(RoomData room, bool editOpenings, Func<int> selectedWall, Func<int> selectedOpening,
        Action<int> selectWall, Action<int> selectOpening, Action changed, Action<string> feedback)
    {
        this.room = room; this.editOpenings = editOpenings;
        this.selectedWall = selectedWall; this.selectedOpening = selectedOpening;
        this.selectWall = selectWall; this.selectOpening = selectOpening;
        this.changed = changed; this.feedback = feedback;
        name = "manual-plan-canvas";
        AddToClassList("manual-plan-canvas");
        widthLabel = DimensionLabel("manual-width-label");
        depthLabel = DimensionLabel("manual-depth-label");
        generateVisualContent += Paint;
        RegisterCallback<GeometryChangedEvent>(_ => RefreshPlan());
        RegisterCallback<PointerDownEvent>(Down);
        RegisterCallback<PointerMoveEvent>(Move);
        RegisterCallback<PointerUpEvent>(e => { if (e.pointerId == pointer) { Release(); e.StopPropagation(); } });
        RegisterCallback<PointerCancelEvent>(e => { if (e.pointerId == pointer) Release(); });
        RegisterCallback<PointerCaptureOutEvent>(e => { if (e.pointerId == pointer) Release(); });
        RegisterCallback<DetachFromPanelEvent>(_ => { pointer = -1; });
    }

    Label DimensionLabel(string className)
    {
        var label = new Label { pickingMode = PickingMode.Ignore };
        label.AddToClassList("manual-dimension-tag"); label.AddToClassList(className); Add(label);
        return label;
    }

    internal void RefreshPlan()
    {
        if (contentRect.width < 2 || contentRect.height < 2) return;
        if (pointer == -1) {
            var area = contentRect;
            float horizontalSpace = Mathf.Max(10f, area.width - 84);
            float verticalSpace = Mathf.Max(10f, area.height - 64);
            scale = Mathf.Min(horizontalSpace / Mathf.Max(.01f, room.w), verticalSpace / Mathf.Max(.01f, room.d));
            origin = new Vector2(area.center.x - room.w * scale / 2, area.center.y + room.d * scale / 2);
        }
        widthLabel.text = $"{room.w * 100:0.#} cm";
        depthLabel.text = $"{room.d * 100:0.#} cm";
        var topMiddle = RoomToCanvas(new Vector2(room.w / 2, room.d));
        var rightMiddle = RoomToCanvas(new Vector2(room.w, room.d / 2));
        widthLabel.style.left = Mathf.Clamp(topMiddle.x - 32, 0, Mathf.Max(0, contentRect.width - 64));
        widthLabel.style.top = Mathf.Clamp(topMiddle.y - 27, 0, Mathf.Max(0, contentRect.height - 18));
        depthLabel.style.left = Mathf.Clamp(rightMiddle.x + 3, 0, Mathf.Max(0, contentRect.width - 42));
        depthLabel.style.top = Mathf.Clamp(rightMiddle.y - 9, 0, Mathf.Max(0, contentRect.height - 18));
        MarkDirtyRepaint();
    }

    public Vector2 RoomToCanvas(Vector2 point) => origin + new Vector2(point.x, -point.y) * scale;
    Vector2 CanvasToRoom(Vector2 point) { var p = (point - origin) / scale; return new Vector2(p.x, -p.y); }

    static float Distance(Vector2 p, Vector2 a, Vector2 b)
    {
        var edge = b - a;
        float t = Mathf.Clamp01(Vector2.Dot(p - a, edge) / Mathf.Max(.000001f, edge.sqrMagnitude));
        return Vector2.Distance(p, a + t * edge);
    }

    static void OpeningPoints(ManualOpening item, Vector2[] pts, out Vector2 a, out Vector2 b)
    {
        var edge = pts[(item.wall + 1) % pts.Length] - pts[item.wall];
        var center = pts[item.wall] + edge * item.t;
        var half = edge.normalized * (.5f * item.width);
        a = center - half; b = center + half;
    }

    void Down(PointerDownEvent e)
    {
        if (!e.isPrimary || e.button != 0 || pointer != -1 || scale <= 0) return;
        Vector2 position = e.localPosition;
        Vector2[] pts = ManualRoomGeometry.Points(room);
        if (pts.Length < 3) return;
        int nearestWall = -1, nearestOpening = -1;
        float slop = e.pointerType == UnityEngine.UIElements.PointerType.touch ? 22f : 14f;
        float bestWall = slop, bestOpening = slop;
        for (int i = 0; i < pts.Length; i++) {
            float d = Distance(position, RoomToCanvas(pts[i]), RoomToCanvas(pts[(i + 1) % pts.Length]));
            if (d <= bestWall) { bestWall = d; nearestWall = i; }
        }
        if (editOpenings) {
            var items = ManualRoomGeometry.Openings(room);
            for (int i = 0; i < items.Count; i++) {
                var item = items[i];
                if (item.wall < 0 || item.wall >= pts.Length) continue;
                OpeningPoints(item, pts, out var a, out var b);
                var start = RoomToCanvas(a); var end = RoomToCanvas(b);
                float d = Distance(position, start, end);
                if (item.kind == "door") {
                    var span = end - start;
                    d = Mathf.Min(d, Distance(position, start, start + new Vector2(span.y, -span.x)));
                }
                if (d < bestOpening) { bestOpening = d; nearestOpening = i; }
            }
        }
        if (nearestWall < 0 && nearestOpening < 0) return;
        wall = nearestWall; opening = nearestOpening;
        if (opening >= 0) {
            var item = ManualRoomGeometry.Openings(room)[opening];
            OpeningPoints(item, pts, out var a, out var b);
            grabOffset = (a + b) * .5f - CanvasToRoom(position);
            selectOpening(opening);
        } else selectWall(wall);
        feedback("");
        if (!editOpenings || opening >= 0) {
            lastPointer = position; pointer = e.pointerId;
            this.CapturePointer(pointer);
        }
        e.StopPropagation();
    }

    void Move(PointerMoveEvent e)
    {
        if (e.pointerId != pointer || pointer == -1) return;
        Vector2 position = e.localPosition;
        bool ok;
        if (editOpenings) {
            ok = ManualRoomGeometry.MoveOpening(room, opening, CanvasToRoom(position) + grabOffset);
        } else {
            var pts = ManualRoomGeometry.Points(room);
            int n = pts.Length;
            var edge = (pts[(wall + 1) % n] - pts[wall]).normalized;
            var delta = CanvasToRoom(position) - CanvasToRoom(lastPointer);
            float offset = Vector2.Dot(delta, new Vector2(edge.y, -edge.x));
            if (Mathf.Abs(offset) < .001f) { e.StopPropagation(); return; }
            // A wall edit can change the stored room origin. Keep an untouched vertex stationary on screen.
            int fixedVertex = (wall + 2) % n;
            Vector2 before = RoomToCanvas(pts[fixedVertex]);
            ok = ManualRoomGeometry.MoveWall(room, wall, offset);
            if (ok) {
                origin += before - RoomToCanvas(ManualRoomGeometry.Points(room)[fixedVertex]);
                lastPointer = position;
            }
        }
        if (ok) {
            feedback(""); changed(); RefreshPlan();
        } else feedback(editOpenings ? "배치할 벽의 빈 구간으로 옮겨 주세요." : "벽이 겹치거나 너무 짧아지는 위치입니다.");
        e.StopPropagation();
    }

    void Release()
    {
        int id = pointer; pointer = -1; wall = -1; opening = -1;
        if (id >= 0 && this.HasPointerCapture(id)) this.ReleasePointer(id);
        RefreshPlan();
    }

    static void Line(Painter2D pen, Vector2 a, Vector2 b, Color color, float width)
    {
        pen.lineWidth = width; pen.strokeColor = color;
        pen.BeginPath(); pen.MoveTo(a); pen.LineTo(b); pen.Stroke();
    }

    static void Polygon(Painter2D pen, Vector2[] pts, Color fill, Color outline, float thickness)
    {
        pen.BeginPath(); pen.MoveTo(pts[0]);
        for (int i = 1; i < pts.Length; i++) pen.LineTo(pts[i]);
        pen.ClosePath(); pen.fillColor = fill; pen.Fill();
        pen.strokeColor = outline; pen.lineWidth = thickness; pen.Stroke();
    }

    static void Dot(Painter2D pen, Vector2 p, float radius, Color fill, Color stroke)
    {
        pen.BeginPath(); pen.Arc(p, radius, 0, 360); pen.ClosePath(); pen.fillColor = fill; pen.Fill();
        pen.lineWidth = 1.3f; pen.strokeColor = stroke; pen.Stroke();
    }

    public static void DrawIcon(MeshGenerationContext context, Rect area, Vector2[] pts)
    {
        if (area.width < 1 || pts.Length < 3) return;
        float s = Mathf.Min(area.width - 6, (area.height - 6) * 1.45f);
        var size = new Vector2(s, s / 1.45f);
        var draw = new Vector2[pts.Length];
        for (int i = 0; i < pts.Length; i++)
            draw[i] = area.center + Vector2.Scale(pts[i] - new Vector2(.5f, .5f), new Vector2(size.x, -size.y));
        Polygon(context.painter2D, draw, new Color32(212, 226, 215, 255), Ink, 2);
    }

    void Paint(MeshGenerationContext context)
    {
        if (scale <= 0 || contentRect.width < 2) return;
        var pts = ManualRoomGeometry.Points(room);
        if (pts.Length < 3) return;
        var pen = context.painter2D;
        var corners = Array.ConvertAll(pts, RoomToCanvas);
        var topLeft = RoomToCanvas(new Vector2(0, room.d));
        var bottomRight = RoomToCanvas(new Vector2(room.w, 0));
        float guideY = topLeft.y - 10;
        Line(pen, new Vector2(topLeft.x, guideY), new Vector2(bottomRight.x, guideY), Guide, .8f);
        foreach (float x in new[] { topLeft.x, bottomRight.x })
            Line(pen, new Vector2(x, guideY - 2), new Vector2(x, guideY + 2), Guide, 1f);
        float guideX = bottomRight.x + 9;
        Line(pen, new Vector2(guideX, topLeft.y), new Vector2(guideX, bottomRight.y), Guide, .8f);
        foreach (float y in new[] { topLeft.y, bottomRight.y })
            Line(pen, new Vector2(guideX - 2, y), new Vector2(guideX + 2, y), Guide, 1f);
        Polygon(pen, corners, Floor, Ink, 3);
        int activeWall = selectedWall();
        if (activeWall >= 0 && activeWall < corners.Length)
            Line(pen, corners[activeWall], corners[(activeWall + 1) % corners.Length], Green, 5);
        for (int i = 0; i < corners.Length; i++) Dot(pen, corners[i], 2.7f, Color.white, Ink);
        var openings = ManualRoomGeometry.Openings(room);
        for (int i = 0; i < openings.Count; i++) {
            var item = openings[i];
            if (item.wall < 0 || item.wall >= pts.Length) continue;
            OpeningPoints(item, pts, out var a, out var b);
            var start = RoomToCanvas(a); var end = RoomToCanvas(b);
            var dir = (end - start).normalized;
            var inward = new Vector2(dir.y, -dir.x);
            var tint = item.kind == "door" ? Door : Window;
            Line(pen, start, end, Color.white, 6);
            if (item.kind == "door") {
                float length = Vector2.Distance(start,end);
                var leaf = start + inward * length;
                Line(pen, start, leaf, tint, 2);
                pen.BeginPath(); pen.MoveTo(end);
                for (int j = 1; j <= 10; j++) {
                    float angle = (Mathf.PI * .5f) * j / 10f;
                    pen.LineTo(start + length * (dir * Mathf.Cos(angle) + inward * Mathf.Sin(angle)));
                }
                pen.strokeColor = tint; pen.lineWidth = 1; pen.Stroke();
            } else {
                Line(pen, start + inward * 2.3f, end + inward * 2.3f, tint, 1.6f);
                Line(pen, start - inward * 2.3f, end - inward * 2.3f, tint, 1.6f);
            }
            if (editOpenings) Dot(pen, (start + end) * .5f, i == selectedOpening() ? 5f : 3.8f,
                i == selectedOpening() ? tint : Color.white, tint);
        }
    }
}
