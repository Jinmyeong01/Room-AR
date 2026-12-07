using System.Collections;
using UnityEngine;
using UnityEngine.UIElements;

public static partial class LightweightMeshPlayCheck
{
    static IEnumerator CheckBlockedFurnitureEdits()
    {
        yield return StartCatalogTestRoom(false, "가구 겹침 점검", 8, 7);
        yield return ChooseCatalogFurniture(Product("DESK-001"));
        var first = Data.furniture[0];
        FurnitureDetails(true); Press("위치 · 회전"); yield return Wait();
        Pose(2, 4, 0); FurnitureDetails(false); yield return Wait();
        yield return ChooseCatalogFurniture(Product("DESK-002"));
        var second = Data.furniture[1];
        FurnitureDetails(true);
        Number("세로 Z (m)", 4.65f); Number("가로 X (m)", 2); yield return Wait();
        Require(first.x == second.x && Mathf.Approximately(second.z, 4.65f), "Two desks set up with a narrow gap");

        // Merely touching is allowed. Crossing the edge by a centimetre is rejected.
        float touching = first.z + (first.d + second.d) * .5f;
        Number("세로 Z (m)", touching); yield return Wait();
        Require(Mathf.Approximately(second.z, touching), "Edge contact is accepted");
        Number("세로 Z (m)", touching - .01f); yield return Wait();
        Require(Mathf.Approximately(second.z, touching) && Mathf.Approximately(Root.Q<FloatField>("세로 Z (m)").value, touching),
            "An overlapping numeric edit restores its field and committed coordinate");
        Number("세로 Z (m)", 4.65f); FurnitureDetails(false);
        Press("기기에 저장"); yield return Wait();
        string saved = JsonUtility.ToJson(Data);

        Press("+15°"); FurnitureDetails(true); Press("+90°"); Number("회전 (°)", 45f);
        Root.Q<Slider>("furniture-rotation").value = 90;
        Require(JsonUtility.ToJson(Data) == saved && !Get<bool>("dirty") && Root.Q<Slider>("furniture-rotation").value == 0,
            "Buttons, numeric angle and slider all reject rotations into a neighbor");

        Press("크기"); yield return Wait();
        Number("깊이 (m)", 1.2f);
        Require(JsonUtility.ToJson(Data) == saved && Mathf.Approximately(Root.Q<FloatField>("깊이 (m)").value, second.d),
            "Resizing a desk into another is refused");
        Number("깊이 (m)", .2f);
        Press("위치 · 회전"); yield return Wait();
        Number("세로 Z (m)", 4.45f);
        Press("크기"); yield return Wait(); Press("상품 기본 크기로 복원"); yield return Wait();
        Require(Mathf.Approximately(second.d, .2f), "Restoring product dimensions rechecks available space");
        Press("위치 · 회전"); yield return Wait();
        Number("세로 Z (m)", 4.65f);
        Press("크기"); yield return Wait(); Press("상품 기본 크기로 복원"); yield return Wait();
        Press("위치 · 회전"); yield return Wait();

        FurnitureDetails(false);
        foreach (var mode in new[] { "3D", "평면" }) {
            Press(mode); yield return Wait();
            Press("기기에 저장"); yield return Wait();
            string before = JsonUtility.ToJson(Data);
            var start = MeshPoint(1);
            var end = start + FloorPanelPoint(new Vector2(first.x, first.z)) - FloorPanelPoint(new Vector2(second.x, second.z));
            Pointer(EventType.MouseDown, start); Pointer(EventType.MouseDrag, end); yield return Wait();
            Require(Get<bool>("blockedDrag") && AllWarningRed(PlacementColors(second)) && JsonUtility.ToJson(Data) == before,
                mode + " marks the intersecting preview red without recording that pose");
            if (mode == "3D") yield return Shot("furniture-overlap-preview");
            Pointer(EventType.MouseUp, end); yield return Wait();
            var model = Invoke<Transform>("ModelFor", second);
            Require(!Get<bool>("blockedDrag") && !AllWarningRed(PlacementColors(second)) && !Get<bool>("dirty") &&
                JsonUtility.ToJson(Data) == before && (model.localPosition - new Vector3(second.x, 0, second.z)).sqrMagnitude < .000001f,
                mode + " rejects an overlapping drop and restores the visible model");
        }

        FurnitureDetails(true); Press("가상 제거"); yield return Wait();
        Pose(first.x, first.z, 0); yield return Wait();
        Press("가구 복원"); yield return Wait();
        Require(second.removed, "Restoring a hidden desk onto another desk is blocked");
        Number("세로 Z (m)", first.z + 2); Press("가구 복원"); yield return Wait();
        Require(!second.removed && !Invoke<bool>("OverlapsPlacedFurniture", second), "The hidden desk can be repositioned then restored");
        FurnitureDetails(false);
    }
}
