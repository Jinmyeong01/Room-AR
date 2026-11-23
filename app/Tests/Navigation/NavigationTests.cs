using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

// Minimal adapters replace only rendering, native AR and Unity serialization.
static class JsonUtility {
    public static string ToJson(object data, bool pretty = false) => JsonSerializer.Serialize(data,
        new JsonSerializerOptions { IncludeFields = true, WriteIndented = pretty });
}
static class Debug { public static void LogException(Exception e) { } }
class Data { public string name = "Room", furniture = "chair@1,2,35"; public int layoutRevision = 5; }
class Session { public bool Live; public int ends; public void End() { Live = false; ends++; } }
class Camera { public bool enabled; }
partial class Harness {
    Data data = new();
    string PathName;
    bool dirty, ARCanEdit;
    string message;
    int screen = 1;
    readonly List<int> screenHistory = new();
    int draftScreen = 10, leaveReturnScreen;
    bool leaveForNewProject, leaveForAppExit, exited, analysisCancelled;
    bool ARLive => ar.Live;
    Session ar = new();
    Camera screenCamera = new();
    void Draw() { }
    void EndPreviewGesture() { }
    void CancelPlanAnalysis() { analysisCancelled = true; }
    void BeginNewProject() { data = new Data(); screen = 10; }
    void HandleBack() => Back();
    void LeaveHome() { exited = true; }
    static int passed, failed;
    static void Check(bool condition, string name) {
        Console.WriteLine((condition ? "PASS: " : "FAIL: ") + name);
        if (condition) passed++; else failed++;
    }
    static void Navigation() {
        var h = new Harness();
        h.Go(4); h.Go(6); h.Go(7); h.Go(8);
        h.ar.Live = true; h.ARCanEdit = false;
        h.ARChanged();
        Check(h.screen == 7, "Lost tracking returns to alignment");
        h.HandleBack();
        Check(h.screen == 6 && !h.ar.Live, "Back after lost tracking reaches preparation and releases AR");
        h.HandleBack();
        Check(h.screen == 4, "Second back after lost tracking reaches editor");
        h = new Harness();
        h.Go(4); h.Go(6); h.Go(7); h.Go(8); h.Go(9); h.HandleBack();
        Check(h.screen == 4, "Completed AR skips ended camera screens");
        h = new Harness();
        h.Go(2); h.Go(3); h.Go(4); h.Go(3); h.HandleBack();
        Check(h.screen == 4, "Editing an earlier form retains return to actual editor");
        h.Go(4); h.Go(3); h.HandleBack();
        Check(h.screen == 4, "Adding furniture from editor returns to editor");
        h = new Harness(); h.Go(4); h.dirty = true;
        string before = JsonUtility.ToJson(h.data);
        h.Projects();
        Check(h.screen == 12, "Dirty project list asks before leaving");
        h.HandleBack();
        Check(h.screen == 4 && h.dirty && before == JsonUtility.ToJson(h.data),
            "Cancel leave keeps edits and dirty flag");
        h.HandleBack();
        Check(h.screen == 1 && h.dirty && h.draftScreen == 4, "Back to home retains resumable draft");
        h.HandleBack();
        Check(h.screen == 12 && !h.exited, "Home back cannot exit with unconfirmed edits");
        h.HandleBack();
        Check(h.screen == 1 && h.dirty && !h.exited, "Cancel exit preserves draft");
        h.HandleBack(); h.FinishLeave(false);
        Check(h.exited && !h.dirty && h.analysisCancelled, "Explicit discard cancels pending analysis before exit");
        h = new Harness(); h.Go(10); h.Go(11); h.Go(2); h.HandleBack();
        Check(h.screen == 11, "Plan route returns from dimensions to uploaded plan");
        h.HandleBack();
        Check(h.screen == 10, "Plan route retains input choice");
    }
    static void Saving(string folder) {
        var h = new Harness { PathName = Path.Combine(folder, "room.json"), dirty = true };
        int revision = h.data.layoutRevision;
        Directory.CreateDirectory(h.PathName + ".tmp"); // Force actual file-write failure.
        Check(!h.Save() && h.data.layoutRevision == revision && h.dirty,
            "Failed save keeps revision and unsaved edits");
        Check(!h.Save() && h.data.layoutRevision == revision && h.dirty,
            "Repeated failure does not inflate revision");
        Directory.Delete(h.PathName + ".tmp");
        Check(h.Save() && h.data.layoutRevision == revision + 1 && !h.dirty,
            "Successful retry increments revision exactly once");
        string persisted = File.ReadAllText(h.PathName);
        using (var saved = JsonDocument.Parse(persisted))
            Check(saved.RootElement.GetProperty("layoutRevision").GetInt32() == revision + 1
                  && saved.RootElement.GetProperty("furniture").GetString() == h.data.furniture,
                  "File retains successful revision and furniture placement");
        int savedRevision = h.data.layoutRevision;
        Check(h.Save() && h.data.layoutRevision == savedRevision, "Unchanged save retains revision");
        File.Delete(h.PathName + ".bak");
        Directory.CreateDirectory(h.PathName + ".bak"); // Force failure after temp JSON is written.
        h.dirty = true; h.data.furniture = "chair@3,4,90";
        Check(!h.Save() && h.data.layoutRevision == savedRevision && h.dirty
              && File.ReadAllText(h.PathName) == persisted,
              "Backup failure preserves saved file and in-memory revision");
        Directory.Delete(h.PathName + ".bak");
        Check(h.Save() && h.data.layoutRevision == savedRevision + 1
              && File.ReadAllText(h.PathName + ".bak") == persisted,
              "Retry after backup failure saves edits once and retains backup");
        h.dirty = true; h.data.name = " "; savedRevision = h.data.layoutRevision;
        Check(!h.Save() && h.data.layoutRevision == savedRevision && h.dirty,
              "Invalid name does not discard edits or increment revision");
    }
    static int Main() {
        string folder = Path.Combine(Path.GetTempPath(), "room-ar-save-" + Guid.NewGuid());
        Directory.CreateDirectory(folder);
        try { Navigation(); Saving(folder); }
        finally { Directory.Delete(folder, true); }
        Console.WriteLine($"RESULT: {passed} passed, {failed} failed. Logic tests only; no Unity Play/device execution.");
        return failed == 0 ? 0 : 1;
    }
}
