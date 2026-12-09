using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

public partial class RoomPrototype
{
    readonly List<int> screenHistory = new();
    int draftScreen = 10;
    int leaveReturnScreen;
    bool leaveForNewProject;
    bool leaveForAppExit;
    InputAction backAction;
    float keyboardLastVisible = -10;
    bool originalBackButtonLeavesApp;

    void InitializeBackNavigation()
    {
        originalBackButtonLeavesApp = Input.backButtonLeavesApp;
        Input.backButtonLeavesApp = false;
        backAction = new InputAction("Back", binding: "<Keyboard>/escape");
        backAction.Enable();
    }
    void PollBackNavigation()
    {
        bool keyboardVisible = TouchScreenKeyboard.visible;
        if (keyboardVisible) keyboardLastVisible = Time.unscaledTime;
        if (backAction == null || !backAction.WasPressedThisFrame()) return;
        if (keyboardVisible || Time.unscaledTime - keyboardLastVisible < .25f) return;
        HandleBack();
    }
    void DisposeBackNavigation()
    {
        if (backAction == null) return;
        backAction.Dispose(); backAction = null;
        Input.backButtonLeavesApp = originalBackButtonLeavesApp;
    }
    void HandleBack() { if (projectDeleteDialog != null) { CloseProjectDeletion(); return; } if (!CancelPreviewOnBack()) Back(); }

    void LeaveHome()
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        using var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
        using var activity = player.GetStatic<AndroidJavaObject>("currentActivity");
        activity.Call<bool>("moveTaskToBack", true);
#elif !UNITY_EDITOR
        Application.Quit();
#endif
    }

    void Go(int next)
    {
        if (next == 1 || next == RoleChoiceScreen || next == SellerScreen) screenHistory.Clear();
        else if (next == 9) screenHistory.RemoveAll(value => value == 13 || (value >= 6 && value <= 8));
        else if (next != screen) screenHistory.Add(screen);
        ShowScreen(next);
    }
    void ReturnToARAlignment()
    {
        // Tracking loss replaces the current camera step. It is not a new visit
        // to which Back should return, and an ended session must not be resumed.
        screenHistory.RemoveAll(value => value == 7 || value == 8);
        ShowScreen(7);
    }
    void ShowScreen(int next)
    {
        EndPreviewGesture();
        if (next == 3 && screen != 3) { top = false; orbitMode = false; }
        if (next == 2 || next == 11) SelectRoomInput("plan");
        if (next >= 14 && next <= 16) SelectRoomInput("manual");
        if (next < 6 || next > 8) { ar?.End(); if (screenCamera != null) screenCamera.enabled = true; }
        screen = next; message = ""; Draw();
    }
    void Back()
    {
        if (screen == 12) { ShowScreen(leaveReturnScreen); return; }
        if (screen == SellerScreen) { Go(RoleChoiceScreen); return; }
        if (screen == RoleChoiceScreen) {
            if (dirty) { ConfirmLeave(false); leaveForAppExit = true; } else LeaveHome();
            return;
        }
        if (screen == 1) {
            if (dirty) { ConfirmLeave(false); leaveForAppExit = true; }
            else Go(RoleChoiceScreen);
            return;
        }
        int previous = screen;
        while (screenHistory.Count > 0 && screenHistory[screenHistory.Count - 1] == screen)
            screenHistory.RemoveAt(screenHistory.Count - 1);
        int target = screenHistory.Count > 0 ? screenHistory[screenHistory.Count - 1] : 1;
        if (screenHistory.Count > 0) screenHistory.RemoveAt(screenHistory.Count - 1);
        if (target >= 7 && target <= 8 && !ARLive) target = 6;
        if (target == 6) { ar?.End(); if (screenCamera != null) screenCamera.enabled = true; }
        if (target == 1 && dirty) draftScreen = previous;
        ShowScreen(target);
    }
    void NavigationButtons(VisualElement header)
    {
        if (screen == RoleChoiceScreen) return;
        if (screen == 1 || screen == SellerScreen) {
            Action(header, "역할 선택", () => Go(RoleChoiceScreen), "nav"); return;
        }
        Action(header, "이전", Back, "nav").name = "back-button";
        if (screen != 12) Action(header, "목록", Projects, "nav");
    }
    void Projects()
    {
        if (dirty) { ConfirmLeave(false); return; }
        screenHistory.Clear(); ShowScreen(1);
    }
    void StartProject()
    {
        if (dirty) { ConfirmLeave(true); return; }
        BeginNewProject();
    }
    void BeginNewProject()
    {
        CancelPlanAnalysis();
        data = new RoomData(); selected = 0; dirty = true; draftScreen = 10;
        screenHistory.Clear(); screenHistory.Add(1); ShowScreen(10);
    }
    void ResumeDraft() { screenHistory.Clear(); Go(draftScreen); }
    void ConfirmLeave(bool newProject)
    {
        leaveReturnScreen = screen; leaveForNewProject = newProject; leaveForAppExit = false; ShowScreen(12);
    }
    void FinishLeave(bool save)
    {
        if (save && !Save()) return;
        if (!save) CancelPlanAnalysis();
        dirty = false; screenHistory.Clear();
        if (leaveForNewProject) BeginNewProject(); else ShowScreen(1);
        if (leaveForAppExit) { leaveForAppExit = false; LeaveHome(); }
    }
    void LeaveScreen()
    {
        Label(body, "입력한 내용을 저장할까요?", "section-title");
        Text("방 정보, 도면 이미지와 가구 배치를 저장하면 목록에서 다시 열 수 있습니다.");
        Action(body, "저장하고 계속", () => FinishLeave(true), "primary");
        Action(body, "저장하지 않고 계속", () => FinishLeave(false), "secondary");
        Action(footer, "계속 편집", Back, "secondary");
    }
    void RoomInputChoice()
    {
        Label(body, "방을 어떻게 구성할까요?", "hero-title");
        Action(body, "도면이 있어요", () => Go(11), "primary");
        Label(body, "도면 AI가 벽과 실내 영역을 분석해 3D 공간을 만듭니다.", "meta");
        Action(body, "도면 없이 직접 만들기", () => Go(14), "secondary");
        Label(body, "방 모양을 고르고 벽, 문, 창문을 실제 방에 맞춰 옮깁니다.", "meta");
    }
    // Each input route keeps the last physical dimensions used for that room.
    void SelectRoomInput(string mode)
    {
        if (data.roomInput == mode) return;
        var current = new Vector3(data.w, data.d, data.h);
        var next = data.alternateRoomSize;
        if (next.x <= 0 || next.y <= 0 || next.z <= 0)
            next = mode == "manual" ? new Vector3(4, 3, 2.4f) : current;
        data.alternateRoomSize = current;
        data.roomInput = mode;
        data.w = next.x;
        data.d = HasAnalyzedPlan ? data.w * data.floorplan.depth / data.floorplan.width : next.y;
        data.h = next.z;
        dirty = true;
    }

    void EditRoomSetup() => Go(HasAnalyzedPlan ? 2 : data.roomInput == "plan" ? 11 : 14);

    void ResetPlanPreviewOnEntry()
    {
        EndPreviewGesture();
        ResetPreviewFraming();
        top = false;
    }

    void FinishManualRoom()
    {
        top = false;
        previewZoom = 1;
        previewPan = Vector3.zero;
        GoToPlacementAfterSetup();
    }

    void GoToPlacementAfterSetup()
    {
        int editor = screenHistory.LastIndexOf(4);
        if (editor >= 0) {
            screenHistory.RemoveRange(editor, screenHistory.Count - editor);
            ShowScreen(4);
        } else Go(4);
    }
}
