using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.XR;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.ARSubsystems;
using UnityEngine.XR.Management;
using Unity.XR.CoreUtils;
#if UNITY_ANDROID
using UnityEngine.Android;
#endif

public sealed partial class RoomARSession : MonoBehaviour
{
    public Action Changed;
    public string Status { get; private set; } = "카메라를 켜고 실제 방의 바닥을 인식합니다.";
    public bool Busy { get; private set; }
    public bool Live => rig != null;
    public bool Tracking => IsRehearsal || (Live && ARSession.state == ARSessionState.SessionTracking && frames > 0 && Time.realtimeSinceStartup - lastFrameAt < 2);
    public bool HasCorner => placement != null;
    public bool HasSingleAnchor { get; private set; }
    public string PlacementFeedback { get; private set; }
    public bool Aligned { get; private set; }
    public bool CanEdit => Aligned && Tracking && placement != null && (IsRehearsal || (cornerAnchor != null && cornerAnchor.trackingState == TrackingState.Tracking));
    public Transform Placement => placement;
    public Camera Camera => cameraView;
    public int FloorCount { get; private set; }
    public int WallCount { get; private set; }
    public bool HasTarget { get; private set; }
    public bool NeedsFloorReference => !singleItemSession && !IsRehearsal && !confirmedFloorY.HasValue;
    public Vector2 TargetScreenPoint;
    public bool PermissionDenied { get; private set; }
    GameObject rig, sessionObject;
    ARSession session;
    ARPlaneManager planes;
    ARRaycastManager raycasts;
    ARAnchorManager anchors;
    ARAnchor cornerAnchor;
    ARCameraManager cameraManager;
    Camera cameraView;
    Transform placement;
    LineRenderer outline;
    XRManagerSettings manager;
    readonly List<ARRaycastHit> hits = new();
    Pose target;
    int generation, frames;
    bool wasTracking;
    float startedAt, lastFrameAt, roomWidth, roomDepth;
    InputAction positionAction, rotationAction, trackingAction;

    Vector2[] roomBoundary;
    Vector3 alignmentCorner;
    bool singleItemSession;
    float? observedFloorY, confirmedFloorY;
    const float FloorTolerance = .10f;

    void SetRoomBoundary(float width, float depth, Vector2[] perimeter)
    {
        roomWidth = width; roomDepth = depth;
        roomBoundary = perimeter ?? new[] { Vector2.zero, new Vector2(width, 0), new Vector2(width, depth), new Vector2(0, depth) };
        var corner = roomBoundary[0];
        foreach (var point in roomBoundary) {
            if (point.y < corner.y || (Mathf.Approximately(point.y, corner.y) && point.x < corner.x))
                corner = point;
        }
        alignmentCorner = new Vector3(corner.x, 0, corner.y);
    }

    public void Begin(float width, float depth, Vector2[] perimeter = null, bool singleItem = false)
    {
        if (Busy || Live) return;
        singleItemSession = singleItem;
        SetRoomBoundary(width, depth, perimeter);
        PermissionDenied = false; Busy = true; generation++;
        startedAt = Time.realtimeSinceStartup;
        Status = "카메라 권한과 AR 지원을 확인하고 있습니다."; Changed?.Invoke();
        StartCoroutine(StartSession(generation));
    }
    IEnumerator StartSession(int token)
    {
#if (UNITY_ANDROID || UNITY_IOS) && !UNITY_EDITOR
#if UNITY_ANDROID
        if (!Permission.HasUserAuthorizedPermission(Permission.Camera)) {
            bool answered = false;
            var callbacks = new PermissionCallbacks();
            callbacks.PermissionGranted += _ => answered = true;
            callbacks.PermissionDenied += _ => answered = true;
            Permission.RequestUserPermission(Permission.Camera, callbacks);
            float deadline = Time.realtimeSinceStartup + 90;
            while (!answered && !Permission.HasUserAuthorizedPermission(Permission.Camera) && Time.realtimeSinceStartup < deadline) yield return null;
            if (token != generation) yield break;
            if (!Permission.HasUserAuthorizedPermission(Permission.Camera)) {
                PermissionDenied = true;
                Fail("카메라 권한이 필요합니다. 앱 설정에서 허용하거나 3D 편집을 이용해 주세요."); yield break;
            }
        }
#elif UNITY_IOS
        if (!Application.HasUserAuthorization(UserAuthorization.WebCam)) {
            yield return Application.RequestUserAuthorization(UserAuthorization.WebCam);
            if (token != generation) yield break;
            if (!Application.HasUserAuthorization(UserAuthorization.WebCam)) {
                PermissionDenied = true;
                Fail("카메라 권한이 필요합니다. 설정에서 카메라를 허용하거나 3D 편집을 이용해 주세요."); yield break;
            }
        }
#endif
        manager = XRGeneralSettings.Instance != null ? XRGeneralSettings.Instance.Manager : null;
        if (manager == null) { Fail("AR 설정을 불러오지 못했습니다. 3D 편집으로 돌아가 주세요."); yield break; }
        if (!manager.isInitializationComplete) yield return manager.InitializeLoader();
        if (token != generation) yield break;
        if (manager.activeLoader == null) { Fail("이 기기에서는 AR을 시작할 수 없습니다. 3D 편집은 계속 이용할 수 있습니다."); yield break; }
        yield return ARSession.CheckAvailability();
        if (token != generation) yield break;
        if (ARSession.state == ARSessionState.NeedsInstall) {
            Status = "AR 서비스 설치·업데이트가 필요합니다."; Changed?.Invoke();
            yield return ARSession.Install();
        }
        if (token != generation) yield break;
        if (ARSession.state != ARSessionState.Ready && ARSession.state != ARSessionState.SessionInitializing && ARSession.state != ARSessionState.SessionTracking) {
            Fail("AR 서비스를 사용할 수 없습니다. 기기 지원 여부와 운영체제·AR 서비스 상태를 확인해 주세요."); yield break;
        }
        manager.StartSubsystems();
        CreateRig();
        Busy = false; startedAt = Time.realtimeSinceStartup;
        Status = "바닥과 벽이 보이도록 휴대폰을 천천히 움직여 주세요.";
        Changed?.Invoke();
#else
        yield return null;
        Fail("실제 카메라 AR은 지원되는 Android·iPhone·iPad에서 사용할 수 있습니다. 이 환경에서는 3D 편집을 이용해 주세요.");
#endif
    }
    void CreateRig()
    {
        rig = new GameObject("Room AR Origin"); rig.SetActive(false);
        var origin = rig.AddComponent<XROrigin>();
        var offset = new GameObject("Camera Offset"); offset.transform.SetParent(rig.transform, false);
        var cameraObject = new GameObject("Room AR Camera"); cameraObject.transform.SetParent(offset.transform, false);
        cameraObject.tag = "MainCamera";
        cameraView = cameraObject.AddComponent<Camera>(); cameraView.nearClipPlane = .05f; cameraView.farClipPlane = 100;
        cameraView.clearFlags = CameraClearFlags.SolidColor; cameraView.backgroundColor = Color.black; cameraView.depth = 10;
        cameraManager = cameraObject.AddComponent<ARCameraManager>();
        cameraManager.requestedFacingDirection = CameraFacingDirection.World;
        cameraManager.frameReceived += OnCameraFrame;
        cameraObject.AddComponent<ARCameraBackground>();
        var driver = cameraObject.AddComponent<TrackedPoseDriver>();
        positionAction = new InputAction("AR Position", InputActionType.Value, "<XRHMD>/centerEyePosition", expectedControlType: "Vector3");
        rotationAction = new InputAction("AR Rotation", InputActionType.Value, "<XRHMD>/centerEyeRotation", expectedControlType: "Quaternion");
        trackingAction = new InputAction("AR Tracking", InputActionType.Value, "<XRHMD>/trackingState", expectedControlType: "Integer");
        positionAction.AddBinding("<HandheldARInputDevice>/devicePosition");
        rotationAction.AddBinding("<HandheldARInputDevice>/deviceRotation");
        trackingAction.AddBinding("<HandheldARInputDevice>/trackingState");
        driver.positionInput = new InputActionProperty(positionAction);
        driver.rotationInput = new InputActionProperty(rotationAction);
        driver.trackingStateInput = new InputActionProperty(trackingAction);
        origin.CameraFloorOffsetObject = offset; origin.Camera = cameraView; origin.CameraYOffset = 0;
        origin.RequestedTrackingOriginMode = XROrigin.TrackingOriginMode.Device;
        planes = rig.AddComponent<ARPlaneManager>();
        planes.requestedDetectionMode = PlaneDetectionMode.Horizontal | PlaneDetectionMode.Vertical;
        raycasts = rig.AddComponent<ARRaycastManager>();
        anchors = rig.AddComponent<ARAnchorManager>();
        sessionObject = new GameObject("Room AR Session"); sessionObject.SetActive(false);
        sessionObject.AddComponent<ARInputManager>();
        session = sessionObject.AddComponent<ARSession>(); session.attemptUpdate = true;
        rig.SetActive(true); sessionObject.SetActive(true);
    }
    void OnCameraFrame(ARCameraFrameEventArgs args) { frames++; lastFrameAt = Time.realtimeSinceStartup; }
    void Update()
    {
        if (Busy && !Live && Time.realtimeSinceStartup - startedAt > 120) { Fail("AR 준비 시간이 길어지고 있습니다. 연결 상태와 AR 서비스를 확인한 뒤 다시 시도해 주세요."); return; }
        if (!Live || IsRehearsal) return;
        bool now = Tracking;
        if ((wasTracking && !now) || ((Aligned || HasSingleAnchor) && (cornerAnchor == null || cornerAnchor.trackingState != TrackingState.Tracking))) {
            ResetAlignment(false);
            Status = "추적이 중단되었습니다. 변경은 유지했습니다. 다시 인식한 뒤 기준점을 지정해 주세요.";
            Changed?.Invoke();
        }
        wasTracking = now;
        int floors = 0, walls = 0;
        float? lowestClassified = null, lowestUnknown = null;
        foreach (var plane in planes.trackables) {
            if (plane.trackingState != TrackingState.Tracking || plane.subsumedBy != null) continue;
            if (plane.alignment == PlaneAlignment.HorizontalUp) {
                if (singleItemSession) floors++;
                else if (plane.center.y < cameraView.transform.position.y && IsFloorCandidate(plane.classifications)) {
                    floors++;
                    float y = plane.center.y;
                    if ((plane.classifications & PlaneClassifications.Floor) != 0)
                        lowestClassified = Mathf.Min(lowestClassified ?? y, y);
                    else
                        lowestUnknown = Mathf.Min(lowestUnknown ?? y, y);
                }
            }
            if (plane.alignment == PlaneAlignment.Vertical) walls++;
        }
        observedFloorY = lowestClassified ?? lowestUnknown;
        FloorCount = floors; WallCount = walls;
        HasTarget = FloorHit(TargetScreenPoint, out target);
        if (frames == 0 && Time.realtimeSinceStartup - startedAt > 20) {
            Fail("카메라 영상을 받지 못했습니다. 다른 카메라 앱을 닫고 다시 시도해 주세요.");
        }
        else if (frames > 0 && Time.realtimeSinceStartup - lastFrameAt > 10) {
            Fail("카메라 영상이 중단되었습니다. 변경은 유지했습니다. AR을 다시 시작해 주세요.");
        }
    }
    bool FloorHit(Vector2 screenPoint, out Pose floor)
    {
        floor = default;
        if (!Tracking || raycasts == null || !raycasts.Raycast(screenPoint, hits, TrackableType.PlaneWithinPolygon)) return false;
        foreach (var hit in hits) {
            var plane = planes.GetPlane(hit.trackableId);
            if (plane == null || plane.alignment != PlaneAlignment.HorizontalUp || plane.trackingState != TrackingState.Tracking || plane.subsumedBy != null) continue;
            float? lockedY = HasCorner ? placement.position.y : confirmedFloorY;
            if (!singleItemSession && !AcceptLayoutFloor(plane.classifications, hit.pose.position.y,
                cameraView.transform.position.y, lockedY ?? observedFloorY)) continue;
            floor = hit.pose;
            if (!singleItemSession && lockedY.HasValue) floor.position.y = lockedY.Value;
            return true;
        }
        return false;
    }

    static bool IsFloorCandidate(PlaneClassifications kind) =>
        kind == PlaneClassifications.None || kind == PlaneClassifications.Floor;

    public static bool AcceptLayoutFloor(PlaneClassifications kind, float y, float cameraY, float? level) =>
        IsFloorCandidate(kind) && level.HasValue && y < cameraY && Mathf.Abs(y - level.Value) <= FloorTolerance;

    public void ConfirmFloorReference()
    {
        if (!NeedsFloorReference || Busy || !FloorHit(TargetScreenPoint, out var floor)) return;
        confirmedFloorY = floor.position.y;
        Status = "바닥 높이를 정했습니다. 이제 도면과 일치하는 방 모서리를 비춰 주세요.";
        Changed?.Invoke();
    }

    public void PlaceSingleFurniture(Vector2 screenPoint)
    {
        if (Busy || IsRehearsal) return;
        if (!FloorHit(screenPoint, out var hit)) {
            PlacementFeedback = "인식된 바닥을 다시 눌러 주세요.";
            Changed?.Invoke();
            return;
        }
        // Preserve the heading when moving the same piece to another spot.
        var heading = HasSingleAnchor ? placement.forward : Vector3.ProjectOnPlane(cameraView.transform.forward, Vector3.up);
        var rotation = heading.sqrMagnitude > .0001f ? Quaternion.LookRotation(heading, Vector3.up) : Quaternion.identity;
        AddAnchor(new Pose(hit.position, rotation), true);
    }
    public void ChooseCorner()
    {
        if (!Tracking || !HasTarget || Busy || HasCorner || NeedsFloorReference) return;
        if (IsRehearsal) { SelectRehearsalCorner(); return; }
        AddAnchor(new Pose(target.position, Quaternion.identity), false);
    }

    async void AddAnchor(Pose pose, bool single)
    {
        var owner = anchors;
        if (owner == null || owner.subsystem == null || !owner.subsystem.running) {
            Status = "바닥 추적을 준비하고 있습니다. 바닥을 다시 눌러 주세요.";
            if (single) PlacementFeedback = Status;
            Changed?.Invoke();
            return;
        }
        Busy = true; int token = generation;
        Status = single ? "가구 위치를 고정하고 있습니다." : "기준 모서리를 고정하고 있습니다.";
        if (single) PlacementFeedback = Status;
        Changed?.Invoke();
        try {
            var result = await owner.TryAddAnchorAsync(pose);
            if (token != generation || !Live) {
                if (result.status.IsSuccess() && result.value != null && owner != null && owner.subsystem != null) owner.TryRemoveAnchor(result.value);
                return;
            }
            if (!result.status.IsSuccess() || result.value == null || !Tracking) {
                if (result.value != null) owner.TryRemoveAnchor(result.value);
                Busy = false; Status = "기준점 고정에 실패했습니다. 바닥을 다시 비추고 시도해 주세요.";
                if (single) PlacementFeedback = Status;
                Changed?.Invoke(); return;
            }
            ReleasePlacement();
            cornerAnchor = result.value;
            HasSingleAnchor = single;
            placement = new GameObject(single ? "Selected Furniture Anchor" : "Shared Room Alignment").transform;
            placement.SetParent(cornerAnchor.transform, false);
            if (!single) {
                var marker = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                marker.name = "Corner Marker"; marker.transform.SetParent(cornerAnchor.transform, false);
                marker.transform.localScale = Vector3.one * .045f;
                marker.GetComponent<Renderer>().sharedMaterial = Resources.Load<Material>("ARGuideMaterial");
                Destroy(marker.GetComponent<Collider>());
            }
            Busy = false; PlacementFeedback = null;
            Status = single ? "가구를 바닥에 놓았습니다." : "같은 바닥에서 방의 깊이 방향 벽을 따라 30cm 이상 떨어진 점을 비춰 주세요.";
            Changed?.Invoke();
        } catch (Exception e) {
            Debug.LogException(e);
            if (token == generation) {
                Busy = false; Status = "기준점을 만들지 못했습니다. 다시 시도해 주세요.";
                if (single) PlacementFeedback = Status;
                Changed?.Invoke();
            }
        }
    }
    public void ChooseDirection()
    {
        if (!HasCorner || Aligned || !Tracking || !HasTarget || Busy) return;
        if (!TryAlignment(placement.position, target.position, out var rotation)) {
            Status = "같은 바닥 높이에서 모서리와 30cm 이상 떨어진 점을 선택해 주세요."; Changed?.Invoke(); return;
        }
        placement.SetPositionAndRotation(placement.position - rotation * alignmentCorner, rotation);
        placement.localScale = Vector3.one;
        var guide = new GameObject("Room Boundary Guide"); guide.transform.SetParent(placement, false);
        outline = guide.AddComponent<LineRenderer>(); outline.useWorldSpace = false; outline.widthMultiplier = .015f;
        outline.sharedMaterial = Resources.Load<Material>("ARGuideMaterial");
        outline.positionCount = roomBoundary.Length + 1;
        for (int i = 0; i < outline.positionCount; ++i) {
            var point = roomBoundary[i % roomBoundary.Length];
            outline.SetPosition(i, new Vector3(point.x, .01f, point.y));
        }
        Aligned = true;
        Status = "방 외곽 가이드와 실제 벽을 비교해 주세요. 크기는 입력한 치수 그대로입니다.";
        Changed?.Invoke();
    }
    public static bool TryAlignment(Vector3 corner, Vector3 wallPoint, out Quaternion rotation)
    {
        rotation = Quaternion.identity;
        if (!float.IsFinite(corner.x + corner.y + corner.z + wallPoint.x + wallPoint.y + wallPoint.z)) return false;
        if (Mathf.Abs(wallPoint.y - corner.y) > .1f) return false;
        var direction = wallPoint - corner; direction.y = 0;
        if (direction.sqrMagnitude < .09f) return false;
        rotation = Quaternion.LookRotation(direction.normalized, Vector3.up); return true;
    }
    public void ResetAlignment(bool notify = true)
    {
        // Invalidate an in-flight anchor result too.
        generation++; Busy = false; Aligned = false; PlacementFeedback = null;
        confirmedFloorY = null;
        ReleasePlacement();
        if (IsRehearsal) SetRehearsalPoint(alignmentCorner);
        Status = IsRehearsal ? "기준 모서리부터 다시 맞춰 주세요." : "가구 옆에 드러난 실제 바닥을 비춰 주세요.";
        if (notify) Changed?.Invoke();
    }
    void ReleasePlacement()
    {
        if (placement != null) {
            var world = placement.Find("Room");
            if (world != null) world.SetParent(null, false);
            Destroy(placement.gameObject);
        }
        if (cornerAnchor != null && anchors != null && anchors.subsystem != null)
            anchors.TryRemoveAnchor(cornerAnchor);
        cornerAnchor = null; placement = null; outline = null; HasSingleAnchor = false;
    }
    public void End()
    {
        generation++; StopAllCoroutines(); ResetAlignment(false);
        IsRehearsal = false; rehearsalMarker = null; FloorCount = WallCount = 0;
        if (cameraManager != null) cameraManager.frameReceived -= OnCameraFrame;
        if (sessionObject != null) { sessionObject.SetActive(false); Destroy(sessionObject); }
        if (rig != null) { rig.SetActive(false); Destroy(rig); }
        rig = null; sessionObject = null; session = null; cameraView = null;
        if (manager != null && manager.isInitializationComplete) { manager.StopSubsystems(); manager.DeinitializeLoader(); }
        positionAction?.Dispose(); rotationAction?.Dispose(); trackingAction?.Dispose();
        positionAction = rotationAction = trackingAction = null;
        frames = 0; wasTracking = false; HasTarget = false; Busy = false;
    }
    void Fail(string text) { End(); Status = text; Changed?.Invoke(); }
    void OnApplicationPause(bool paused)
    {
        if (!Live || IsRehearsal) return;
        if (paused) { ResetAlignment(false); session.enabled = false; Status = "앱으로 돌아오면 방을 다시 인식해 주세요."; Changed?.Invoke(); }
        else {
#if UNITY_ANDROID && !UNITY_EDITOR
            if (!Permission.HasUserAuthorizedPermission(Permission.Camera)) { PermissionDenied = true; Fail("카메라 권한이 해제되었습니다. 앱 설정에서 다시 허용해 주세요."); return; }
#elif UNITY_IOS && !UNITY_EDITOR
            if (!Application.HasUserAuthorization(UserAuthorization.WebCam)) { PermissionDenied = true; Fail("카메라 권한이 해제되었습니다. 앱 설정에서 다시 허용해 주세요."); return; }
#endif
            startedAt = lastFrameAt = Time.realtimeSinceStartup;
            frames = 0;
            session.enabled = true; Status = "방을 다시 인식한 뒤 기준점을 맞춰 주세요."; Changed?.Invoke();
        }
    }
    public void OpenSettings()
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        using var unity = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
        using var activity = unity.GetStatic<AndroidJavaObject>("currentActivity");
        using var uriClass = new AndroidJavaClass("android.net.Uri");
        using var uri = uriClass.CallStatic<AndroidJavaObject>("parse", "package:" + Application.identifier);
        using var intent = new AndroidJavaObject("android.content.Intent", "android.settings.APPLICATION_DETAILS_SETTINGS", uri);
        activity.Call("startActivity", intent);
#elif UNITY_IOS && !UNITY_EDITOR
        Application.OpenURL("app-settings:");
#endif
    }
    void OnDestroy() { End(); }
}
