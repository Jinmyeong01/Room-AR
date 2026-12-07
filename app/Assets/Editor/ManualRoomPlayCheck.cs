using System;
using System.Collections;
using System.Linq;
using UnityEngine;
using UnityEngine.UIElements;

public static partial class LightweightMeshPlayCheck
{
    static float Cross2D(Vector2 a, Vector2 b) => a.x * b.y - a.y * b.x;

    static void CheckManualShapes()
    {
        var room = JsonUtility.FromJson<RoomData>("{\"roomInput\":\"manual\",\"w\":6,\"d\":5,\"h\":2.6}");
        Require(ManualRoomGeometry.Points(room).Length == 4 && ManualRoomGeometry.Openings(room).Count == 0,
            "Older manual saves have a rectangular floor and no unintended openings");
        foreach (var id in ManualRoomGeometry.PresetIds) {
            ManualRoomGeometry.SetPreset(room, id);
            var points = ManualRoomGeometry.Points(room);
            var triangles = ManualRoomGeometry.Triangulate(points);
            float polygonArea = 0, triangulatedArea = 0;
            for (int i = 0; i < points.Length; i++)
                polygonArea += Cross2D(points[i], points[(i + 1) % points.Length]) / 2f;
            Require(triangles.Length == 3 * (points.Length - 2), "Complete floor triangulation for shape " + id);
            for (int i = 0; i < triangles.Length; i += 3) {
                var a = points[triangles[i]];
                var b = points[triangles[i + 1]];
                var c = points[triangles[i + 2]];
                float area = Cross2D(b - a, c - a) / 2f;
                if (area <= 0 || !ManualRoomGeometry.Contains(room, (a + b + c) / 3f))
                    throw new InvalidOperationException("Invalid floor triangle in shape " + id);
                triangulatedArea += area;
            }
            Require(Mathf.Abs(triangulatedArea - polygonArea) < .001f,
                "Floor triangles cover the exact area of " + id);
        }
        ManualRoomGeometry.SetPreset(room, "rect");
        int door = ManualRoomGeometry.AddOpening(room, "door", 0);
        var start = ManualRoomGeometry.Points(room)[0];
        ManualRoomGeometry.MoveOpening(room, door, start);
        var opening = ManualRoomGeometry.Openings(room)[door];
        var vertices = ManualRoomGeometry.Points(room);
        float wallLength = Vector2.Distance(vertices[opening.wall], vertices[(opening.wall + 1) % vertices.Length]);
        Require(Mathf.Min(opening.t, 1 - opening.t) * wallLength >= opening.width / 2f - .001f,
            "Dragging a door to a corner keeps the complete opening on its wall");
        CheckManualOrientation();
        var notched = new RoomData { w = 6, d = 5 };
        ManualRoomGeometry.SetPreset(notched, "u");
        var table = new FurnitureData { x = 3, z = 4.3f, w = 3.6f, d = .5f };
        Require(!ManualRoomGeometry.ContainsFurniture(notched, table),
            "Furniture spanning the cutout of a U-shaped room stays outside even when all four corners fit");
        table.z = 2;
        Require(ManualRoomGeometry.ContainsFurniture(notched, table), "The same table fits fully inside the U-shaped room");
    }

    static void CheckManualOrientation()
    {
        var room = new RoomData { w = 6, d = 5, h = 2.6f };
        ManualRoomGeometry.SetPreset(room, "l");
        var item = new FurnitureData { x = 1.5f, z = .9f, w = .8f, d = .4f, yaw = 30 };
        room.furniture.Add(item);
        int door = ManualRoomGeometry.AddOpening(room, "door", 0);
        int window = ManualRoomGeometry.AddOpening(room, "window", 1);
        ManualRoomGeometry.MoveOpening(room, door, new Vector2(1.7f, 0));
        ManualRoomGeometry.MoveOpening(room, window, new Vector2(6, 3.4f));
        var points = ManualRoomGeometry.Points(room);
        var openings = ManualRoomGeometry.Openings(room).Select(o => OpeningCenter(room, o)).ToArray();
        var position = new Vector2(item.x, item.z);

        void Check(Func<Vector2,Vector2> transform, float width, float depth, float yaw, string operation)
        {
            var actual = ManualRoomGeometry.Points(room);
            bool Matches(Vector2 a, Vector2 b) => (a-b).sqrMagnitude < .000001f;
            Require(Mathf.Abs(room.w - width) < .001f && Mathf.Abs(room.d - depth) < .001f
                && actual.Length == points.Length && points.All(p => actual.Any(v => Matches(v, transform(p))))
                && ManualRoomGeometry.Triangulate(actual).Length == 3 * (points.Length - 2),
                operation + " preserves the asymmetrical floor outline and its winding");
            var attached = ManualRoomGeometry.Openings(room);
            Require(attached.Count == 2 && attached[door].kind == "door" && attached[window].kind == "window"
                && Matches(OpeningCenter(room, attached[door]), transform(openings[door]))
                && Matches(OpeningCenter(room, attached[window]), transform(openings[window])),
                operation + " carries both openings with their walls");
            Require(Matches(new Vector2(item.x, item.z), transform(position))
                && Mathf.Abs(Mathf.DeltaAngle(item.yaw, yaw)) < .001f
                && Mathf.Abs(item.w - .8f) < .001f && Mathf.Abs(item.d - .4f) < .001f,
                operation + " preserves the furnishing's dimensions and relative orientation");
        }

        ManualRoomGeometry.RotateRoom(room);
        Check(p => new Vector2(p.y, 6-p.x), 5, 6, 120, "Quarter turn");
        for (int i = 0; i < 3; i++) ManualRoomGeometry.RotateRoom(room);
        Check(p => p, 6, 5, 30, "Four quarter turns");
        ManualRoomGeometry.MirrorRoom(room);
        Check(p => new Vector2(6-p.x, p.y), 6, 5, -30, "Horizontal mirror");
        ManualRoomGeometry.MirrorRoom(room);
        Check(p => p, 6, 5, 30, "Double mirror");
    }

    static void PressManual(string name)
    {
        var button = Root.Q<Button>(name);
        Require(button != null && button.enabledInHierarchy, "Manual room control is available: " + name);
        Press(button);
    }

    static void ManualCm(string name, float value)
    {
        var field = Root.Q<FloatField>(name);
        if (field == null) throw new InvalidOperationException("Missing manual-room dimension: " + name);
        field.value = value;
    }

    static Vector2 OpeningCenter(RoomData room, ManualOpening opening)
    {
        var points = ManualRoomGeometry.Points(room);
        return Vector2.Lerp(points[opening.wall], points[(opening.wall + 1) % points.Length], opening.t);
    }

    static IEnumerator DragManual(Vector2 start, Vector2 end)
    {
        var canvas = Root.Q("manual-plan-canvas");
        canvas.GetFirstAncestorOfType<ScrollView>()?.ScrollTo(canvas);
        yield return Wait();
        var toCanvas = canvas.GetType().GetMethod("RoomToCanvas");
        if (toCanvas == null) throw new InvalidOperationException("Missing room-canvas coordinate conversion");
        Vector2 PanelPoint(Vector2 metres) =>
            canvas.LocalToWorld((Vector2)toCanvas.Invoke(canvas, new object[] { metres }));
        var from = PanelPoint(start);
        var to = PanelPoint(end);
        Pointer(EventType.MouseDown, from, target: canvas);
        yield return Wait(.05f);
        Require(canvas.HasPointerCapture(PointerId.mousePointerId), "The room canvas captures the selected drag handle");
        Pointer(EventType.MouseDrag, to, target: canvas);
        yield return Wait(.05f);
        Pointer(EventType.MouseUp, to, target: canvas);
        yield return Wait();
        Require(!canvas.HasPointerCapture(PointerId.mousePointerId), "Releasing the drag handle ends room canvas capture");
    }

    static IEnumerator CheckManualBuilder()
    {
        Require(ManualRoomGeometry.PresetIds.All(id => Root.Q<Button>("manual-shape-" + id) != null),
            "All six room shapes are selectable in the no-plan workflow");
        PressManual("manual-shape-l"); yield return Wait();
        Require(ManualRoomGeometry.Points(Data).Length == 6, "L-shape selection changes the footprint");
        yield return Shot("18-manual-room-shapes");
        PressManual("manual-shape-next"); yield return Wait();
        Require(Get<int>("screen") == 15, "Shape selection leads to wall dimensions");
        var firstOutline = ManualRoomGeometry.Points(Data);
        float originalWidth = Data.w, originalDepth = Data.d;
        PressManual("manual-mirror-room"); yield return Wait();
        PressManual("manual-rotate-room"); yield return Wait();
        var oriented = ManualRoomGeometry.Points(Data);
        Require(firstOutline.All(p => oriented.Any(v => Vector2.Distance(v, new Vector2(p.y, p.x)) < .001f))
            && Mathf.Abs(Data.w - originalDepth) < .001f && Mathf.Abs(Data.d - originalWidth) < .001f,
            "Mirror and rotate controls reorient the selected L-shaped room");
        ManualCm("manual-room-width", 600); ManualCm("manual-room-depth", 500); ManualCm("manual-room-height", 260);
        yield return Wait();
        Require(Mathf.Abs(Data.w - 6f) < .001f && Mathf.Abs(Data.d - 5f) < .001f && Mathf.Abs(Data.h - 2.6f) < .001f,
            "Width, depth and ceiling height in centimetres become real room metres");
        var points = ManualRoomGeometry.Points(Data);
        int longest = Enumerable.Range(0, points.Length)
            .OrderByDescending(i => (points[(i + 1) % points.Length] - points[i]).sqrMagnitude).First();
        var wall = points[(longest + 1) % points.Length] - points[longest];
        var middle = points[longest] + wall * .5f;
        var outward = new Vector2(wall.y, -wall.x).normalized;
        yield return DragManual(middle, middle + .45f * outward);
        Require(Data.w > 6.2f || Data.d > 5.2f, "Dragging an exterior wall changes its measured room size");
        ManualCm("manual-room-width", 600); ManualCm("manual-room-depth", 500);
        yield return Wait();
        yield return Shot("19-manual-room-dimensions");
        PressManual("manual-size-next"); yield return Wait();
        Require(Get<int>("screen") == 16, "Wall dimensions lead to door and window placement");
        PressManual("manual-add-door"); yield return Wait();
        var openings = ManualRoomGeometry.Openings(Data);
        Require(openings.Count == 1 && openings[0].kind == "door", "Door control creates a wall-anchored doorway");
        PressManual("manual-add-window"); yield return Wait();
        Require(openings.Count == 2 && openings[1].kind == "window", "Window control adds a separate opening");
        ManualCm("manual-opening-width", 80); ManualCm("manual-opening-height", 90); ManualCm("manual-opening-sill", 85);
        yield return Wait();
        var window = openings[1];
        Require(Mathf.Abs(window.width - .8f) < .001f && Mathf.Abs(window.height - .9f) < .001f
            && Mathf.Abs(window.sill - .85f) < .001f, "Selected window stores its width, height and sill in metres");
        points = ManualRoomGeometry.Points(Data);
        int otherWall = Enumerable.Range(0, points.Length).Where(i => openings.All(o => o.wall != i))
            .OrderByDescending(i => Vector2.Distance(points[i], points[(i + 1) % points.Length])).First();
        var destination = Vector2.Lerp(points[otherWall], points[(otherWall + 1) % points.Length], .5f);
        yield return DragManual(OpeningCenter(Data, window), destination);
        Require(window.wall == otherWall && Vector2.Distance(OpeningCenter(Data, window), destination) < .1f,
            "Dragging a window snaps it to the targeted wall position");

        var door = openings[0];
        var from = OpeningCenter(Data, door);
        float t = door.t < .5f ? .67f : .33f;
        destination = Vector2.Lerp(points[door.wall], points[(door.wall + 1) % points.Length], t);
        yield return DragManual(from, destination);
        Require(Vector2.Distance(OpeningCenter(Data, door), destination) < .1f,
            "A door moves along its wall independently of the window");
        PressManual("manual-add-door"); yield return Wait();
        PressManual("manual-delete-opening"); yield return Wait();
        Require(openings.Count == 2, "Deleting the selected opening keeps the other two");
        yield return Shot("20-manual-room-openings");
        string edited = JsonUtility.ToJson(Data);
        Press("이전"); yield return Wait();
        Require(Get<int>("screen") == 15 && JsonUtility.ToJson(Data) == edited, "Back retains walls and openings");
        PressManual("manual-size-next"); yield return Wait();
        PressManual("manual-finish"); yield return Wait();
        Require(Get<int>("screen") == 4 && !Get<bool>("top"), "Completing room setup opens 3D furniture placement directly");
        var shell = Get<Transform>("world").Find("Manual room");
        Require(shell != null && shell.Find("Floor")?.GetComponent<MeshFilter>()?.sharedMesh != null,
            "The hand-built room has a generated floor mesh in the placement scene");
        for (int i = 0; i < openings.Count; i++) {
            var opening = openings[i];
            string kind = opening.kind == "door" ? "Door" : "Window";
            Require(shell.Find($"Wall {opening.wall + 1}/{kind} {i + 1}") != null,
                kind + " appears on its chosen 3D wall");
        }
        yield return Shot("21-manual-room-3d");
        Press("방 치수 수정"); yield return Wait();
        Press("구성 방법 다시 선택"); yield return Wait();
        Press("도면이 있어요"); yield return Wait();
        Require(Data.roomInput == "plan" && Mathf.Abs(Data.w - 12f) < .001f &&
            Mathf.Abs(Data.d - Data.w * Data.floorplan.depth / Data.floorplan.width) < .001f,
            "Switching to the analyzed plan restores its confirmed scale");
        Press("구성 방법 다시 선택"); yield return Wait();
        Press("도면 없이 직접 만들기"); yield return Wait();
        Require(Mathf.Abs(Data.w - 6f) < .001f && Mathf.Abs(Data.d - 5f) < .001f &&
            ManualRoomGeometry.Openings(Data).Count == 2,
            "Switching back restores the manual footprint dimensions and openings");
        PressManual("manual-shape-next"); yield return Wait();
        PressManual("manual-size-next"); yield return Wait();
        PressManual("manual-finish"); yield return Wait();
    }

    static Color[] PlacementColors(FurnitureData furniture)
    {
        var renderers = Invoke<Transform>("ModelFor", furniture).GetComponentsInChildren<Renderer>();
        if (renderers.Length == 0) throw new InvalidOperationException("Missing furniture renderers");
        var properties = new MaterialPropertyBlock();
        return renderers.SelectMany(renderer => {
            renderer.GetPropertyBlock(properties);
            return renderer.sharedMaterials.Select(material => properties.HasColor("_BaseColor")
                ? properties.GetColor("_BaseColor") : material.GetColor("_BaseColor"));
        }).ToArray();
    }

    static bool AllWarningRed(Color[] colors) =>
        colors.All(c => c.r > .5f && c.r > 2 * c.g && c.r > 2 * c.b);

    static Vector2 FloorPanelPoint(Vector2 floor)
    {
        var camera = Get<Camera>("cam");
        var viewport = camera.WorldToViewportPoint(new Vector3(floor.x, 0, floor.y));
        var rect = Preview.contentRect;
        return Preview.LocalToWorld(new Vector2(rect.x + rect.width * viewport.x, rect.y + rect.height * (1 - viewport.y)));
    }

    static IEnumerator CheckFurnitureBoundaryFeedback()
    {
        const int index = 1;
        var desk = Data.furniture[index];
        var original = new Vector2(desk.x, desk.z);
        float originalYaw = desk.yaw;
        void SelectDesk() => Press(PlacedFurnitureCard(desk));
        SelectDesk(); yield return Wait();
        // This L room has its missing corner on the lower right. Its interior corner
        // follows the edited outline, even after resizing, mirroring and rotating it.
        var notch = ManualRoomGeometry.Points(Data).Single(p => p.x > .01f && p.x < Data.w - .01f && p.y > .01f && p.y < Data.d - .01f);
        float rotatedHalfWidth = (desk.w + desk.d) * Mathf.Sqrt(.5f) / 2;
        float clearance = (rotatedHalfWidth + desk.w / 2) / 2;
        var crossing = new Vector2(notch.x - clearance, notch.y * .5f);
        Pose(crossing.x, crossing.y, 0); yield return Wait();
        Require(!AllWarningRed(PlacementColors(desk)) && Invoke<bool>("FurnitureInsideRoom", desk),
            "The same desk at the cutout edge fits until its footprint is rotated");
        Pose(original.x, original.y, 45); yield return Wait();
        var outside = new Vector2((notch.x + Data.w) * .5f, notch.y * .5f);
        foreach (var mode in new[] { "3D", "평면" }) {
            Press(mode); yield return Wait();
            var normal = PlacementColors(desk);
            var chairColors = PlacementColors(Data.furniture[0]);
            Require(!AllWarningRed(normal) && Invoke<bool>("FurnitureInsideRoom", desk), mode + " starts with a valid desk and its usual tint");
            var from = MeshPoint(index);
            Vector2 To(Vector2 destination) => from + FloorPanelPoint(destination) - FloorPanelPoint(original);
            Pointer(EventType.MouseDown, from); yield return Wait(.05f);
            Pointer(EventType.MouseDrag, To(crossing)); yield return Wait();
            Require(Preview.HasPointerCapture(PointerId.mousePointerId) && Vector2.Distance(new Vector2(desk.x, desk.z), crossing) < .025f &&
                ManualRoomGeometry.Contains(Data, crossing) && AllWarningRed(PlacementColors(desk)),
                mode + " live drag turns the desk red when its rotated corner crosses the L cutout while its center still fits");
            Pointer(EventType.MouseDrag, To(outside)); yield return Wait();
            Require(AllWarningRed(PlacementColors(desk)) && chairColors.SequenceEqual(PlacementColors(Data.furniture[0])),
                mode + " colors only the furniture outside the floor");
            if (mode == "3D") yield return Shot("22-furniture-outside");
            Pointer(EventType.MouseDrag, from); yield return Wait();
            Require(Preview.HasPointerCapture(PointerId.mousePointerId) && normal.SequenceEqual(PlacementColors(desk)),
                mode + " restores the original desk color immediately when dragged back inside");
            Pointer(EventType.MouseUp, from); yield return Wait();
            if (mode == "3D") yield return Shot("23-furniture-inside");
        }
        Pose(outside.x, outside.y, 45); yield return Wait();
        Press("기기에 저장"); yield return Wait();
        string projectName = Data.name;
        Press("목록"); yield return Wait();
        Press(Row(projectName)); yield return Wait();
        desk = Data.furniture[index];
        Require(Vector2.Distance(new Vector2(desk.x, desk.z), outside) < .025f && AllWarningRed(PlacementColors(desk)),
            "Reopening an outside placement restores its location and red warning while unselected");
        SelectDesk(); yield return Wait();
        Pose(original.x, original.y, originalYaw); yield return Wait();
        Press("3D"); yield return Wait();
    }

    static IEnumerator CheckBasicFurnitureBoundary()
    {
        Press("기본 가구"); yield return Wait(); Press(Row("책상")); yield return Wait();
        var desk = Data.furniture.Last();
        Pose(1.5f, 1, 0); yield return Wait();
        var original = PlacementColors(desk);
        Pose(-.5f, 1, 0); yield return Wait();
        Require(original.Length > 1 && AllWarningRed(PlacementColors(desk)),
            "All parts of basic furniture turn red after a numeric edit places it outside");
        Pose(1.5f, 1, 0); yield return Wait();
        Require(original.SequenceEqual(PlacementColors(desk)), "Basic furniture restores every part's original tint inside");
    }
}
