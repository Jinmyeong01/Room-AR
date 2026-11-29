using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UIElements;

public static partial class LightweightMeshPlayCheck
{
    static IEnumerator CheckARItemDrag(RoomARSession session)
    {
        var viewport = Get<VisualElement>("arViewport");
        var models = Get<List<GameObject>>("models");
        var camera = session.Camera;
        var item = Data.furniture[0];
        var otherSerialized = Data.furniture.Skip(1).Select(f => JsonUtility.ToJson(f)).ToArray();
        var otherPositions = models.Skip(1).Select(m => m.transform.position).ToArray();
        var placement = session.Placement;
        var original = new Vector2(item.x, item.z);
        var originalRotation = item.yaw;
        var originalCameraPose = new Pose(camera.transform.position, camera.transform.rotation);
        // Aim at these two items just as the user would move the handset in the room.
        var focus = placement.TransformPoint(new Vector3(1.4f, 0, 1.4f));
        var eye = focus + placement.TransformVector(new Vector3(-.4f, 4.5f, -1.4f));
        camera.transform.SetPositionAndRotation(eye, Quaternion.LookRotation(focus - eye, placement.forward));
        Vector2 Panel(Vector3 world) {
            var p = camera.WorldToViewportPoint(world);
            var rect = viewport.worldBound;
            return new Vector2(rect.xMin + p.x * rect.width, rect.yMax - p.y * rect.height);
        }
        Vector2 Surface() {
            var filter = models[0].GetComponentInChildren<MeshFilter>();
            var mesh = filter.sharedMesh;
            var vertices = mesh.vertices; var tris = mesh.triangles;
            for (int i = 0; i < tris.Length; i += 63) {
                var p = (vertices[tris[i]] + vertices[tris[i+1]] + vertices[tris[i+2]]) / 3;
                var world = filter.transform.TransformPoint(p);
                var point = Panel(world);
                if (!viewport.worldBound.Contains(point)) continue;
                if (Invoke<int>("FurnitureAlongRay", camera.ViewportPointToRay(camera.WorldToViewportPoint(world))) == 0)
                    return point;
            }
            var center = filter.GetComponent<Renderer>().bounds.center;
            var panelCenter = Panel(center);
            throw new Exception($"AR camera cannot see the first product mesh at {center}. Panel point {panelCenter}, viewport {viewport.worldBound}, camera pixels {camera.pixelRect}, root {Root.layout}, screen {Screen.width}x{Screen.height}, first ID {Get<List<int>>("modelIndices")[0]}, camera {camera.transform.position}, anchor {placement.position}/{placement.eulerAngles}");
        }
        Vector2 DragTo(Vector2 start, Vector2 to) =>
            start + Panel(placement.TransformPoint(new Vector3(to.x, 0, to.y))) - Panel(models[0].transform.position);
        void Down(Vector2 point) => Pointer(EventType.MouseDown, point, 0, viewport);
        void Move(Vector2 point) => Pointer(EventType.MouseDrag, point, 0, viewport);
        void Up(Vector2 point) => Pointer(EventType.MouseUp, point, 0, viewport);

        // Start with a different chip selected, then tap an actual visible triangle.
        Press(Root.Query<Button>().ToList().First(b => b.text == Data.furniture[1].name || b.text == Data.furniture[1].name + " · 선택됨"));
        yield return Wait();
        viewport = Get<VisualElement>("arViewport");
        yield return Shot("ar-before-individual-drag");
        var start = Surface();
        Down(start); Up(start); yield return Wait();
        Require(Get<int>("selected") == 0 && Button(item.name + " · 선택됨") != null &&
            Vector2.Distance(original, new Vector2(item.x, item.z)) < .001f, "AR mesh tap selects only the touched item without moving it");

        var destination = new Vector2(1.15f, 1.85f);
        var end = DragTo(start, destination);
        Down(start); Move(end);
        Require(Vector3.Distance(models[0].transform.localPosition, new Vector3(destination.x, 0, destination.y)) < .005f &&
            Vector2.Distance(original, new Vector2(item.x,item.z)) < .001f, "AR drag previews the selected mesh on the rotated anchor before drop");
        Up(end); yield return Wait();
        Require(Vector2.Distance(destination, new Vector2(item.x,item.z)) < .005f && item.yaw == originalRotation &&
            models.Skip(1).Select(m => m.transform.position).SequenceEqual(otherPositions) &&
            Data.furniture.Skip(1).Select(f => JsonUtility.ToJson(f)).SequenceEqual(otherSerialized),
            "AR drag commits just the touched furniture, with every other mesh and record fixed");

        var saved = JsonUtility.ToJson(Data);
        var occupied = Data.furniture[1];
        foreach (var blocked in new[] {new Vector2(occupied.x, occupied.z), new Vector2(.05f, destination.y)}) {
            start = Surface(); end = DragTo(start, blocked);
            Down(start); Move(end);
            var renderer = models[0].GetComponentInChildren<Renderer>();
            var block = new MaterialPropertyBlock(); renderer.GetPropertyBlock(block);
            var color = block.GetColor("_BaseColor");
            Require(Get<string>("arDragIssue") != null && color.r > .85f && color.g < .15f,
                "Invalid AR drag turns the selected item red at " + blocked);
            Up(end); yield return Wait();
            Require(saved == JsonUtility.ToJson(Data) &&
                Vector3.Distance(models[0].transform.localPosition, new Vector3(destination.x,0,destination.y)) < .005f,
                "Invalid AR drop restores original pose and other furniture at " + blocked);
        }
        start = Surface(); end = DragTo(start, original);
        Down(start); Move(end);
        using (var cancel = PointerCancelEvent.GetPooled(new Event {type = EventType.MouseUp, mousePosition = end}))
            SendPointerEvent(viewport, cancel);
        yield return Wait();
        Require(saved == JsonUtility.ToJson(Data) && Get<int>("arDragPointer") < 0 &&
            Vector3.Distance(models[0].transform.localPosition, new Vector3(destination.x,0,destination.y)) < .005f,
            "A cancelled AR gesture leaves every committed pose intact");
        yield return Shot("ar-drag-selected-furniture");
        camera.transform.SetPositionAndRotation(originalCameraPose.position, originalCameraPose.rotation);
    }
}
