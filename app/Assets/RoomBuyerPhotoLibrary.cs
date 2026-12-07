using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.UIElements;

public partial class RoomPrototype
{
    const string BuyerModelRoute = "/api/buyer/models";
    [Serializable] sealed class BuyerPhotoList { public BuyerPhotoModel[] models = null; }
    [Serializable] sealed class BuyerPhotoModel
    {
        public string id = "", name = "", state = "", visualMeshSha256 = "";
        public int revision = 0, widthMm = 0, depthMm = 0, heightMm = 0;
        public bool measured = false;

        public CatalogItem ConfirmedProduct()
        {
            if (state != "confirmed" || revision <= 0 || !Guid.TryParseExact(id, "N", out _) ||
                string.IsNullOrWhiteSpace(name) || !RegistryMeshCache.ValidHash(visualMeshSha256) ||
                widthMm <= 0 || depthMm <= 0 || heightMm <= 0) return null;
            return new CatalogItem {
                id = "photo-" + id, name = name, type = "사진 가구",
                widthMm = widthMm, depthMm = depthMm, heightMm = heightMm,
                visualMesh = "registry", visualMeshSha256 = visualMeshSha256
            };
        }
    }

    void DrawBuyerPhotoLibrary(VisualElement parent)
    {
        var library = Box(parent, "link-result");
        var lifetime = new CancellationTokenSource();
        var token = lifetime.Token;
        library.RegisterCallback<DetachFromPanelEvent>(_ => { lifetime.Cancel(); lifetime.Dispose(); });
        Label(library, "내가 확정한 가구", "field-label");
        var note = Label(library, "", "note");
        var rows = Box(library, "link-result");
        bool busy = false, automatic = true;
        string endpoint = null, owner = null, previous = null;

        async Task Place(BuyerPhotoModel model, CatalogItem product)
        {
            string cache = Application.persistentDataPath;
            if (!await Task.Run(() => RegistryMeshCache.Contains(cache, product.visualMeshSha256), token)) {
                string route = BuyerModelRoute + "/" + model.id + "/mesh?revision=" + model.revision;
                byte[] bytes = await RegistryBytes(endpoint, route, null, RegistryMeshCache.MaxMeshBytes, token, owner);
                await Task.Run(() => RegistryMeshCache.Store(cache, product.visualMeshSha256, bytes), token);
            }
            token.ThrowIfCancellationRequested();
            AddPlacedFurniture(product.Place(), true);
        }

        async Task Refresh()
        {
            endpoint = await SellerEndpoint(token);
            token.ThrowIfCancellationRequested();
            owner = BuyerPhotoOwner(endpoint);
            byte[] bytes = await RegistryBytes(endpoint, BuyerModelRoute, null, 1024 * 1024, token, owner);
            token.ThrowIfCancellationRequested();
            string json = Encoding.UTF8.GetString(bytes);
            if (json == previous) return;
            var models = JsonUtility.FromJson<BuyerPhotoList>(json)?.models;
            if (models == null) throw new InvalidDataException("가구 목록을 읽을 수 없습니다.");
            rows.Clear();
            foreach (var model in models) {
                var product = model?.ConfirmedProduct();
                if (product == null) continue;
                var row = Box(rows, "link-result");
                var title = Action(row, product.name + " 배치", () => Run(() => Place(model, product)), "secondary");
                title.name = "place-photo-" + model.id;
                Label(row, $"{model.widthMm / 10f:0.#} × {model.depthMm / 10f:0.#} × {model.heightMm / 10f:0.#} cm" +
                    (model.measured ? "" : " · 추정 크기"), "meta");
            }
            previous = json;
            note.text = rows.childCount == 0 ? "사진으로 만든 가구를 확정하면 여기에 표시됩니다." : "";
        }

        async void Run(Func<Task> action)
        {
            if (busy || token.IsCancellationRequested) return;
            busy = true;
            try { await action(); automatic = true; }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (Exception e) {
                if (!token.IsCancellationRequested) {
                    previous = null; automatic = false;
                    note.text = "가구를 불러올 수 없습니다. " + e.Message;
                }
            } finally { busy = false; }
        }

        Action(library, "목록 새로고침", () => Run(Refresh), "text-action");
        library.schedule.Execute(() => { if (automatic) Run(Refresh); }).Every(5000);
    }
}
