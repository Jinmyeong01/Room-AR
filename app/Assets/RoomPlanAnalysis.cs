using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Security.Cryptography;
using UnityEngine;
using UnityEngine.UIElements;

public partial class RoomPrototype
{
    [Serializable] class PlanRuntimeConfig { public string python, modelDir; }
    bool planAnalyzing, planCancel;
    string planAnalysisState = "";
    System.Diagnostics.Process planProcess;
    CancellationTokenSource remotePlanCancel;
    static readonly HttpClient planClient = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) {
        Timeout = TimeSpan.FromSeconds(195), MaxResponseContentBufferSize = 24 * 1024 * 1024
    };
    AnalyzedFloorplan renderedPlan;
    Mesh wallPlanMesh;
    readonly List<Mesh> roomPlanMeshes = new();
    Texture2D analyzedPlanTexture;
    string loadedAnalysisPreview;
    bool HasAnalyzedPlan => data.roomInput == "plan" && data.floorplan != null && data.floorplan.schema == "room-ar-floorplan/1";
    float PlanScale => HasAnalyzedPlan ? data.w / data.floorplan.width : 1;

    static string PlanImageHash(string encoded) {
        using var hash=SHA256.Create();
        return BitConverter.ToString(hash.ComputeHash(Convert.FromBase64String(encoded))).Replace("-", "").ToLowerInvariant();
    }
    void StartPlanAnalysis() { if (!planAnalyzing && HasPlanImage) StartCoroutine(AnalyzePlanRoutine()); }
    void CancelPlanAnalysis() {
        planCancel=true;
        remotePlanCancel?.Cancel();
        try { if(planProcess!=null && !planProcess.HasExited)planProcess.Kill(); } catch { }
    }
    IEnumerator AnalyzePlanRoutine()
    {
        var endpoint = RoomRegistrySettings.BaseUrl;
        if (!string.IsNullOrEmpty(endpoint)) {
            yield return AnalyzeOnServer(endpoint);
            yield break;
        }
#if UNITY_EDITOR
        string job=null, imageHash=null, projectId=data.projectId;
        System.Threading.Tasks.Task<string> stdout=null, stderr=null;
        Exception setupError=null;
        try {
            var configPath=Path.GetFullPath(Path.Combine(Application.dataPath,"../UserSettings/floorplan-ai.json"));
            if(!File.Exists(configPath)) throw new IOException("이 컴퓨터의 도면 분석 환경 설정이 없습니다. Tools/floorplan-ai의 설치 안내를 확인해 주세요.");
            var config=JsonUtility.FromJson<PlanRuntimeConfig>(File.ReadAllText(configPath));
            if(config==null || !File.Exists(config.python) || !Directory.Exists(config.modelDir))throw new IOException("도면 분석 Python 또는 모델 폴더를 찾을 수 없습니다.");
            imageHash=PlanImageHash(data.planImageBase64);
            job=Path.Combine(Application.temporaryCachePath,"floorplan-ai",Guid.NewGuid().ToString("N"));Directory.CreateDirectory(job);
            var input=Path.Combine(job,"input.image");File.WriteAllBytes(input,Convert.FromBase64String(data.planImageBase64));
            var script=Path.GetFullPath(Path.Combine(Application.dataPath,"../Tools/floorplan-ai/analyze.py"));
            var start=new System.Diagnostics.ProcessStartInfo(config.python) { UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true };
            string Quote(string value)=>"\""+value.Replace("\\","\\\\").Replace("\"","\\\"")+"\"";
            start.Arguments=Quote(script)+" --image "+Quote(input)+" --model-dir "+Quote(config.modelDir)+" --output "+Quote(Path.Combine(job,"result.json"));
            start.EnvironmentVariables["PYTHONNOUSERSITE"]="1";
            planProcess=System.Diagnostics.Process.Start(start);
            stdout=planProcess.StandardOutput.ReadToEndAsync();stderr=planProcess.StandardError.ReadToEndAsync();
        } catch(Exception e) { setupError=e; }
        if(setupError!=null) { planProcess?.Dispose();planProcess=null;message="도면 분석을 시작하지 못했습니다: "+setupError.Message;Draw();yield break; }
        planAnalyzing=true;planCancel=false;planAnalysisState="도면에서 벽과 실내 공간을 분석하고 있습니다…";Draw();
        float began=Time.realtimeSinceStartup;
        while(!planProcess.HasExited) {
            if(planCancel || Time.realtimeSinceStartup-began>180) { CancelPlanAnalysis();break; }
            yield return null;
        }
        if(!planProcess.HasExited) { // Killing the child is asynchronous on some platforms.
            while(!planProcess.HasExited)yield return null;
        }
        while(!stdout.IsCompleted || !stderr.IsCompleted)yield return null;
        bool success=false;
        try {
            if(planCancel)throw new IOException("분석을 취소했습니다. 기존 도면과 배치는 유지됩니다.");
            if(planProcess.ExitCode!=0)throw new IOException(stderr.Result.Trim().Length>0?stderr.Result.Trim():"AI 분석이 완료되지 않았습니다.");
            if(data.projectId!=projectId || !HasPlanImage || PlanImageHash(data.planImageBase64)!=imageHash)
                throw new IOException("입력 도면이 변경되어 이전 분석 결과를 적용하지 않았습니다.");
            var result=JsonUtility.FromJson<AnalyzedFloorplan>(File.ReadAllText(Path.Combine(job,"result.json")));
            FloorplanGeometry.Validate(result);
            if(result.imageSha256!=imageHash)throw new IOException("분석 결과와 입력 도면이 일치하지 않습니다.");
            result.previewBase64=Convert.ToBase64String(File.ReadAllBytes(Path.Combine(job,"result.overlay.png")));
            ReleaseAnalyzedPlanAssets();data.floorplan=result;data.selectedPlanRoom=result.rooms[0].id;
            data.planScaleConfirmed=false;if(data.roomInput=="plan")data.d=data.w*result.depth/result.width;dirty=true;success=true;
            planAnalysisState=$"벽과 실내 영역 {result.rooms.Length}개를 만들었습니다. 실제 크기를 확인해 주세요.";
        } catch(Exception e) { planAnalysisState=e.Message.Length>500?e.Message.Substring(0,500):e.Message; }
        finally { planProcess.Dispose();planProcess=null;planAnalyzing=false; }
        if(screen==11){Draw();message=planAnalysisState;}else message=success?"도면 분석이 완료되었습니다. 도면 입력 화면에서 확인해 주세요.":planAnalysisState;
#else
        planAnalysisState="도면을 분석할 서버 주소를 연결 설정에 저장한 뒤 ‘도면 AI 분석’을 눌러 주세요."; message=planAnalysisState; Draw();
        yield break;
#endif
    }

    static async Task<string> RequestFloorplan(string endpoint, byte[] image, CancellationToken cancel)
    {
        if (!RoomRegistrySettings.IsValid(endpoint)) throw new IOException("서버 주소를 확인해 주세요.");
        using var content = new ByteArrayContent(image);
        content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/octet-stream");
        using var response = await planClient.PostAsync(endpoint.TrimEnd('/') + "/api/floorplans/analyze", content, cancel).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode)
            throw new IOException(response.StatusCode == System.Net.HttpStatusCode.ServiceUnavailable
                ? "서버가 분석을 시작할 수 없습니다. 서버 설정을 확인하거나 잠시 후 다시 시도해 주세요."
                : "도면을 분석하지 못했습니다. 다른 도면으로 다시 시도해 주세요.");
        return await response.Content.ReadAsStringAsync().ConfigureAwait(false);
    }

    IEnumerator AnalyzeOnServer(string endpoint)
    {
        string encoded = data.planImageBase64, project = data.projectId;
        var cancel = new CancellationTokenSource();
        remotePlanCancel = cancel;
        planAnalyzing = true;
        planCancel = false;
        planAnalysisState = "서버에서 도면의 벽과 방을 분석하고 있습니다…";
        Draw();
        var job = RequestFloorplan(endpoint, Convert.FromBase64String(encoded), cancel.Token);
        while (!job.IsCompleted) yield return null;
        try {
            if (planCancel || project != data.projectId || data.planImageBase64 != encoded)
                throw new OperationCanceledException();
            var result = JsonUtility.FromJson<AnalyzedFloorplan>(job.GetAwaiter().GetResult());
            FloorplanGeometry.Validate(result);
            if (result.imageSha256 != PlanImageHash(encoded)) throw new IOException("분석 결과가 선택한 도면과 다릅니다.");
            ReleaseAnalyzedPlanAssets();
            data.floorplan = result;
            data.selectedPlanRoom = result.rooms[0].id;
            data.planScaleConfirmed = false;
            if (data.roomInput == "plan") data.d = data.w * result.depth / result.width;
            dirty = true;
            planAnalysisState = $"실내 영역 {result.rooms.Length}개를 만들었습니다. 실제 크기를 입력해 주세요.";
        } catch (OperationCanceledException) {
            planAnalysisState = "도면 분석이 취소되었거나 응답 시간이 지났습니다.";
        } catch (Exception e) {
            planAnalysisState = "분석 실패 · " + e.Message;
        } finally {
            planAnalyzing = false;
            remotePlanCancel = null;
            cancel.Dispose();
        }
        message = planAnalysisState;
        if (screen == 11) Draw();
    }

    void AddAnalysisPreview(VisualElement parent)
    {
        if(!HasAnalyzedPlan || string.IsNullOrEmpty(data.floorplan.previewBase64))return;
        try {
            if(analyzedPlanTexture==null || loadedAnalysisPreview!=data.floorplan.previewBase64) {
                if(analyzedPlanTexture!=null)Destroy(analyzedPlanTexture);
                analyzedPlanTexture=new Texture2D(2,2);
                if(!analyzedPlanTexture.LoadImage(Convert.FromBase64String(data.floorplan.previewBase64)))return;
                loadedAnalysisPreview=data.floorplan.previewBase64;
            }
            var picture=new Image {image=analyzedPlanTexture,scaleMode=ScaleMode.ScaleToFit,name="floorplan-analysis-preview"};picture.AddToClassList("floorplan-image");parent.Add(picture);
        } catch { Label(parent,"분석 미리보기를 읽지 못했습니다.","note"); }
    }

    // Keep view choices for this session when switching between saved projects.
    // Legacy rooms without an ID use the current in-memory room as their key.
    readonly Dictionary<object, bool> planWallViews = new();
    object WallViewKey => string.IsNullOrEmpty(data.projectId) ? (object)data : data.projectId;
    bool ShowLowPlanWalls => planWallViews.TryGetValue(WallViewKey, out bool low)
        ? low : data.furniture.Exists(item => !item.removed);

    void TogglePlanWalls()
    {
        planWallViews[WallViewKey] = !ShowLowPlanWalls;
        Draw();
    }

    void BuildAnalyzedPlan()
    {
        if(!HasAnalyzedPlan)return;
        var p=data.floorplan;
        if(renderedPlan!=p) {
            ReleaseAnalyzedPlanMeshes();FloorplanGeometry.Validate(p);
            wallPlanMesh=FloorplanGeometry.Build(p.wall,p.width,p.depth);
            foreach(var room in p.rooms)roomPlanMeshes.Add(FloorplanGeometry.Build(room.rectangles,p.width,p.depth));
            renderedPlan=p;
        }
        var rootPlan=new GameObject("AI floorplan");rootPlan.transform.SetParent(world,false);
        void Attach(string name,Mesh mesh,float bottom,float height,Color color) {
            var g=new GameObject(name);g.transform.SetParent(rootPlan.transform,false);g.transform.localPosition=new Vector3(0,bottom,0);
            g.transform.localScale=new Vector3(PlanScale,height,PlanScale);g.AddComponent<MeshFilter>().sharedMesh=mesh;
            FurnitureVisualMeshes.ApplyMaterial(g.AddComponent<MeshRenderer>(),furnitureMaterial,color);
        }
        Attach("AI walls",wallPlanMesh,0,ShowLowPlanWalls ? Mathf.Min(.25f, data.h) : data.h,new Color(.77f,.79f,.77f));
        for(int i=0;i<p.rooms.Length;i++) {
            var r=p.rooms[i];var color=r.id==data.selectedPlanRoom?new Color(.72f,.83f,.76f):Color.Lerp(new Color(.82f,.79f,.70f),new Color(.73f,.80f,.83f),(i%4)/3f);
            Attach("AI room "+r.id,roomPlanMeshes[i],-.04f,.04f,color);
        }
    }
    void PlanPlacementTools()
    {
        var row = Box(body, "section-row plan-placement-tools");
        var rooms = data.floorplan.rooms;
        var current = Array.Find(rooms, r => r.id == data.selectedPlanRoom) ?? rooms[0];
        var selector = new Button { name = "placement-room", text = "배치할 방 · " + RoomDisplayName(current) };
        selector.AddToClassList("action");
        selector.AddToClassList("plan-room-field");
        var arrow = new VisualElement { pickingMode = PickingMode.Ignore };
        arrow.AddToClassList("room-selector-arrow");
        selector.Add(arrow);
        row.Add(selector);
        Action(row, ShowLowPlanWalls ? "벽 전체 높이 보기" : "벽 낮게 보기", TogglePlanWalls, "nav");
        var options = Box(body, "plan-room-options");
        options.style.display = DisplayStyle.None;
        void SetOpen(bool open) {
            options.style.display = open ? DisplayStyle.Flex : DisplayStyle.None;
            selector.EnableInClassList("is-open", open);
        }
        selector.clicked += () => SetOpen(options.style.display.value == DisplayStyle.None);
        foreach (var room in rooms) {
            var choice = Action(options, RoomDisplayName(room), () => {
                if (data.selectedPlanRoom != room.id) {
                    data.selectedPlanRoom = room.id;
                    dirty = true;
                    selector.text = "배치할 방 · " + RoomDisplayName(room);
                    foreach (var option in options.Children())
                        option.EnableInClassList("selected", option.name == "placement-room-" + room.id);
                    Rebuild();
                }
                SetOpen(false);
                selector.Focus();
            }, "plan-room-option");
            choice.name = "placement-room-" + room.id;
            choice.EnableInClassList("selected", current.id == room.id);
        }
        if (!data.planScaleConfirmed) Label(body, "방 치수에서 도면의 실제 너비를 확인해 주세요.", "note");
    }
    static string RoomDisplayName(PlanRegion room)
    {
        string number = room.id.StartsWith("room-", StringComparison.Ordinal) ? room.id.Substring(5) : room.id;
        return string.IsNullOrEmpty(room.label) ? number : room.label + " " + number;
    }
    void ReleaseAnalyzedPlanMeshes() {
        if(wallPlanMesh!=null)Destroy(wallPlanMesh);wallPlanMesh=null;
        foreach(var mesh in roomPlanMeshes)if(mesh!=null)Destroy(mesh);
        roomPlanMeshes.Clear();renderedPlan=null;
    }
    void ReleaseAnalyzedPlanAssets() {
        placementFloor = null;
        ReleaseAnalyzedPlanMeshes();if(analyzedPlanTexture!=null)Destroy(analyzedPlanTexture);analyzedPlanTexture=null;loadedAnalysisPreview=null;
    }
}
