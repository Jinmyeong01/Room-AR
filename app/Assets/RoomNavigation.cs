using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

public partial class RoomPrototype
{
    readonly List<int> backHistory = new();
    InputAction backAction;
    VisualElement leaveDialog;
    float keyboardLastVisible = -10;

    void InitializeBackNavigation()
    {
        Input.backButtonLeavesApp = false;
        backAction = new InputAction("Back", binding: "<Keyboard>/escape");
        backAction.Enable();
    }

    void PollBackNavigation()
    {
        bool keyboardVisible = TouchScreenKeyboard.visible;
        if (keyboardVisible) keyboardLastVisible = Time.unscaledTime;
        if (backAction == null || !backAction.WasPressedThisFrame()) return;
        // Let the native keyboard consume the first back press.
        if (keyboardVisible || Time.unscaledTime - keyboardLastVisible < .25f) return;
        HandleBack();
    }

    void RememberScreen(int destination)
    {
        if (destination == screen) return;
        if (destination == 1) { backHistory.Clear(); return; }
        // AR completion ends the session. Its previous camera pages cannot be resumed.
        if (destination == 9) {
            backHistory.RemoveAll(value => value >= 6 && value <= 8);
            return;
        }
        int existing = backHistory.LastIndexOf(destination);
        if (existing >= 0) backHistory.RemoveRange(existing, backHistory.Count - existing);
        else backHistory.Add(screen);
    }

    void HandleBack()
    {
        if (leaveDialog != null) { CloseLeaveDialog(); return; }
        if (screen == 1) { LeaveHome(); return; }
        int previous = backHistory.Count > 0 ? backHistory[backHistory.Count - 1] : 1;
        if (previous == 1) { Projects(); return; }
        if (previous == 6) {
            ar?.End();
            if (screenCamera != null) screenCamera.enabled = true;
        }
        Go(previous);
    }

    void LeaveHome()
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        using var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
        using var activity = player.GetStatic<AndroidJavaObject>("currentActivity");
        activity.Call<bool>("moveTaskToBack", true);
#else
        Application.Quit();
#endif
    }

    void CloseLeaveDialog()
    {
        leaveDialog?.RemoveFromHierarchy();
        leaveDialog = null;
        page?.SetEnabled(true);
    }

    void ConfirmLeaveProject()
    {
        if (leaveDialog != null) return;
        page.SetEnabled(false);
        leaveDialog = new VisualElement { name = "leave-project-dialog" };
        leaveDialog.style.position = Position.Absolute;
        leaveDialog.style.left = leaveDialog.style.right = 0;
        leaveDialog.style.top = leaveDialog.style.bottom = 0;
        leaveDialog.style.backgroundColor = new Color(0, 0, 0, .4f);
        leaveDialog.style.justifyContent = Justify.Center;
        leaveDialog.style.paddingLeft = leaveDialog.style.paddingRight = 24;
        root.Add(leaveDialog);
        var panel = Box(leaveDialog, "leave-panel");
        panel.style.backgroundColor = new Color(.988f, .988f, .98f);
        panel.style.paddingLeft = panel.style.paddingRight = 24;
        panel.style.paddingTop = panel.style.paddingBottom = 24;
        panel.style.borderTopLeftRadius = panel.style.borderTopRightRadius = 20;
        panel.style.borderBottomLeftRadius = panel.style.borderBottomRightRadius = 20;
        Label(panel, "변경 사항을 저장할까요?", "row-title");
        Label(panel, "저장하면 다음에 이어서 편집할 수 있어요.", "copy");
        Action(panel, "저장하고 나가기", () => {
            if (!Save()) {
                var error = panel.Q<Label>("save-error");
                if (error == null) { error = Label(panel, message, "field-error"); error.name = "save-error"; }
                error.text = message;
                return;
            }
            CloseLeaveDialog(); Go(1);
        }, "primary");
        Action(panel, "저장하지 않고 나가기", () => {
            dirty = false; CloseLeaveDialog(); Go(1);
        }, "secondary");
        Action(panel, "계속 편집", CloseLeaveDialog, "text-action").Focus();
    }
}
