using UnityEngine;

// The rehearsal supplies a flat virtual surface in place of device raycasts.
// Alignment, furniture meshes, size and edits follow the same path as camera AR.
public sealed partial class RoomARSession
{
    public bool IsRehearsal { get; private set; }
    Transform rehearsalMarker;

    public void BeginRehearsal(float width, float depth, Vector2[] perimeter = null)
    {
        if (Busy || Live) return;
        IsRehearsal = true;
        SetRoomBoundary(width, depth, perimeter);
        rig = new GameObject("AR rehearsal");
        cameraView = new GameObject("Rehearsal camera").AddComponent<Camera>();
        cameraView.transform.SetParent(rig.transform, false);
        cameraView.depth = 10;
        cameraView.clearFlags = CameraClearFlags.SolidColor;
        cameraView.backgroundColor = new Color(.19f, .26f, .26f);
        cameraView.orthographic = true;
        var center = new Vector3(width, 0, depth) * .5f;
        var span = Mathf.Max(width, depth, 1f);
        cameraView.transform.position = center + new Vector3(.65f, 1.45f, -1.5f) * span;
        cameraView.transform.LookAt(center);
        cameraView.farClipPlane = Mathf.Max(100f, span * 5f);
        var material = Resources.Load<Material>("FurnitureMaterial");
        var floor = RehearsalPrimitive("Virtual floor", PrimitiveType.Cube, material, new Color(.60f, .69f, .68f));
        floor.localPosition = center + Vector3.down * .04f;
        floor.localScale = new Vector3(width * 1.35f + .5f, .08f, depth * 1.35f + .5f);
        // Dark narrow strips mark the sample room's reference axes.
        var x = RehearsalPrimitive("Width", PrimitiveType.Cube, material, new Color(.19f,.35f,.37f));
        x.localPosition = new Vector3(width * .5f,.005f,0);
        x.localScale = new Vector3(width,.01f,.025f);
        var z = RehearsalPrimitive("Depth", PrimitiveType.Cube, material, new Color(.19f,.35f,.37f));
        z.localPosition = new Vector3(0,.005f,depth * .5f);
        z.localScale = new Vector3(.025f,.01f,depth);
        rehearsalMarker = RehearsalPrimitive("Selected floor point", PrimitiveType.Cylinder, material, new Color(.98f,.56f,.12f));
        float markerSize = Mathf.Max(.09f,span * .027f);
        rehearsalMarker.localScale = new Vector3(markerSize,.024f,markerSize);
        FloorCount = 1;
        SetRehearsalPoint(alignmentCorner);
        Status = "가상 바닥을 클릭해 기준 모서리와 깊이 방향을 정하세요.";
        Changed?.Invoke();
    }

    Transform RehearsalPrimitive(string label, PrimitiveType kind, Material material, Color color)
    {
        var obj = GameObject.CreatePrimitive(kind);
        obj.name = label;
        obj.transform.SetParent(rig.transform, false);
        var collider = obj.GetComponent<Collider>();
        collider.enabled = false;
        Destroy(collider);
        FurnitureVisualMeshes.ApplyMaterial(obj.GetComponent<Renderer>(), material, color);
        return obj.transform;
    }

    public void FrameRehearsal(Rect viewport)
    {
        if (!IsRehearsal || viewport.width < 1 || viewport.height < 1) return;
        cameraView.pixelRect = viewport;
        // Fit the diagonal even with a narrow portrait viewport.
        float diagonal = Mathf.Sqrt(roomWidth * roomWidth + roomDepth * roomDepth);
        float aspect = viewport.width / viewport.height;
        cameraView.orthographicSize = Mathf.Max(1f, diagonal * .68f / Mathf.Min(aspect, 1f));
    }

    public void AimRehearsal(Vector2 screenPoint)
    {
        if (!IsRehearsal || !cameraView.pixelRect.Contains(screenPoint)) return;
        var ray = cameraView.ScreenPointToRay(screenPoint);
        var ground = new Plane(Vector3.up, Vector3.zero);
        if (!ground.Raycast(ray, out float distance)) return;
        Vector3 hit = ray.GetPoint(distance);
        float xPad = roomWidth * .175f + .25f, zPad = roomDepth * .175f + .25f;
        if (hit.x < -xPad || hit.x > roomWidth + xPad || hit.z < -zPad || hit.z > roomDepth + zPad) {
            HasTarget = false;
            rehearsalMarker.gameObject.SetActive(false);
            return;
        }
        SetRehearsalPoint(hit);
    }

    void SetRehearsalPoint(Vector3 point)
    {
        HasTarget = true;
        target = new Pose(point, Quaternion.identity);
        rehearsalMarker.gameObject.SetActive(true);
        rehearsalMarker.position = point + Vector3.up * .03f;
    }

    void SelectRehearsalCorner()
    {
        placement = new GameObject("Shared Room Alignment").transform;
        placement.SetParent(rig.transform, false);
        placement.position = target.position;
        SetRehearsalPoint(placement.position + Vector3.forward * Mathf.Min(roomDepth, 1f));
        Status = "깊이 방향의 두 번째 점을 클릭하거나 표시된 점을 사용하세요.";
        Changed?.Invoke();
    }

    public bool TryFloorTarget(out Vector2 roomPoint)
    {
        roomPoint = default;
        if (!CanEdit || !HasTarget) return false;
        var local = placement.InverseTransformPoint(target.position);
        if (Mathf.Abs(local.y) > .1f) return false;
        roomPoint = new Vector2(local.x, local.z);
        return true;
    }
}
