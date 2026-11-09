using UnityEditor;
using UnityEditor.PackageManager;
using UnityEditor.PackageManager.Requests;
using UnityEngine;
public static class ARPackageInstaller
{
    static AddAndRemoveRequest request;
    static double deadline;
    public static void Install()
    {
        request = Client.AddAndRemove(new[] { "com.unity.xr.arfoundation", "com.unity.xr.arcore" });
        deadline = EditorApplication.timeSinceStartup + 600;
        EditorApplication.update += Poll;
    }
    static void Poll()
    {
        if (!request.IsCompleted) {
            if (EditorApplication.timeSinceStartup > deadline) { Debug.LogError("AR package installation timeout"); EditorApplication.Exit(2); }
            return;
        }
        EditorApplication.update -= Poll;
        if (request.Status == StatusCode.Success) { foreach (var p in request.Result) if (p.name.Contains("xr.")) Debug.Log(p.name + "@" + p.version); EditorApplication.Exit(0); }
        else { Debug.LogError(request.Error.message); EditorApplication.Exit(1); }
    }
}
