using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.UIElements;

public partial class RoomPrototype
{
    [Serializable] sealed class RegistryResult { public string status = ""; public CatalogItem[] products = null; public string nextCursor = ""; }
    [Serializable] sealed class RegistrationRequest { public string url, requesterId; }
    static readonly HttpClient registryClient = new HttpClient(new HttpClientHandler {
        AllowAutoRedirect = false, UseCookies = false
    });

    async Task<byte[]> RegistryBytes(string endpoint, string route, string payload, int limit, CancellationToken token, string bearer = null)
    {
        bool allowed = RoomRegistrySettings.IsValid(endpoint);
#if UNITY_EDITOR_OSX || UNITY_STANDALONE_OSX
        allowed |= !string.IsNullOrEmpty(localSellerUrl) && endpoint == localSellerUrl;
#endif
        if (!allowed) throw new InvalidDataException("서버 연결 설정에서 주소를 확인해 주세요.");
        using var request = new HttpRequestMessage(payload == null ? HttpMethod.Get : HttpMethod.Post, endpoint.TrimEnd('/') + route);
        if (bearer != null)
            request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", bearer);
        if (payload != null) request.Content = new StringContent(payload, Encoding.UTF8, "application/json");
        using var response = await registryClient.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode) throw new HttpRequestException("서버가 요청을 처리하지 못했습니다 (" + (int)response.StatusCode + ").");
        if (response.Content.Headers.ContentLength > limit) throw new InvalidDataException("서버 응답 크기가 제한을 넘었습니다.");
        using var stream = await response.Content.ReadAsStreamAsync().ConfigureAwait(false);
        using var buffer = new MemoryStream();
        var block = new byte[65536];
        int count;
        while ((count = await stream.ReadAsync(block, 0, block.Length, token).ConfigureAwait(false)) > 0) {
            if (buffer.Length + count > limit) throw new InvalidDataException("서버 응답 크기가 제한을 넘었습니다.");
            buffer.Write(block, 0, count);
        }
        return buffer.ToArray();
    }

    static string RegistryRequester()
    {
        const string key = "RoomRegistry.Requester";
        var existing = PlayerPrefs.GetString(key, "");
        if (existing.Length > 0) return existing;
        string id = Guid.NewGuid().ToString("N");
        PlayerPrefs.SetString(key, id);
        PlayerPrefs.Save();
        return id;
    }

    static bool IsPublishedProduct(CatalogItem item) =>
        item != null && !string.IsNullOrWhiteSpace(item.id) && !string.IsNullOrWhiteSpace(item.name) &&
        item.widthMm > 0 && item.depthMm > 0 && item.heightMm > 0 && item.visualHeightMm >= 0 &&
        RegistryMeshCache.ValidHash(item.visualMeshSha256) && item.meshUrl == "/api/meshes/" + item.visualMeshSha256;

    async Task CacheRegistryProduct(string endpoint, CatalogItem item, CancellationToken token)
    {
        if (!IsPublishedProduct(item)) throw new InvalidDataException("등록된 모델의 치수 또는 파일 정보가 잘못되었습니다.");
        var path = Application.persistentDataPath;
        if (!await Task.Run(() => RegistryMeshCache.Contains(path, item.visualMeshSha256), token)) {
            var bytes = await RegistryBytes(endpoint, item.meshUrl, null, RegistryMeshCache.MaxMeshBytes, token);
            token.ThrowIfCancellationRequested();
            await Task.Run(() => RegistryMeshCache.Store(path, item.visualMeshSha256, bytes), token);
        }
        token.ThrowIfCancellationRequested();
        item.visualMesh = "registry";
    }

    // Bundle cards remain usable while the seller's published versions load.
    void BindPublishedCatalog(VisualElement grid, VisualElement controls, string category,
        Func<CatalogItem, Action, VisualElement> addCard, Action filter)
    {
        var lifetime = new CancellationTokenSource();
        var token = lifetime.Token;
        grid.RegisterCallback<DetachFromPanelEvent>(_ => { lifetime.Cancel(); lifetime.Dispose(); });
        var tiles = new Dictionary<string, VisualElement>();
        var previewed = new HashSet<VisualElement>();
        var note = Label(controls, "", "note");
        note.style.display = DisplayStyle.None;
        string endpoint = null;
        bool listing = false, previewing = false, placing = false;

        void Status(string message) {
            note.text = message;
            note.style.display = message.Length == 0 ? DisplayStyle.None : DisplayStyle.Flex;
        }
        async void Place(CatalogItem item) {
            if (placing || token.IsCancellationRequested) return;
            placing = true;
            Status("3D 모델을 불러오는 중입니다.");
            try {
                await CacheRegistryProduct(endpoint, item, token);
                Status("");
                AddPlacedFurniture(item.Place(), true);
            } catch (Exception e) {
                if (!token.IsCancellationRequested) Status("가구를 배치할 수 없습니다. " + e.Message);
            } finally { placing = false; }
        }
        async void Refresh() {
            if (listing || token.IsCancellationRequested) return;
            listing = true;
            try {
                endpoint = await SellerEndpoint(token);
                var products = new Dictionary<string, CatalogItem>();
                string cursor = "";
                do {
                    string route = "/api/products?type=" + Uri.EscapeDataString(category) + "&after=" + Uri.EscapeDataString(cursor);
                    var bytes = await RegistryBytes(endpoint, route, null, 1024 * 1024, token);
                    token.ThrowIfCancellationRequested();
                    var page = JsonUtility.FromJson<RegistryResult>(Encoding.UTF8.GetString(bytes));
                    if (page?.products == null) throw new InvalidDataException("등록된 가구 목록을 읽을 수 없습니다.");
                    foreach (var product in page.products) {
                        if (!IsPublishedProduct(product) || product.type != category || products.ContainsKey(product.id))
                            throw new InvalidDataException("등록 상품 정보가 올바르지 않습니다.");
                        product.visualMesh = "registry";
                        products.Add(product.id, product);
                    }
                    if (!string.IsNullOrEmpty(page.nextCursor) && string.CompareOrdinal(page.nextCursor, cursor) <= 0)
                        throw new InvalidDataException("등록 상품 목록 순서가 올바르지 않습니다.");
                    cursor = page.nextCursor;
                } while (!string.IsNullOrEmpty(cursor));
                foreach (string id in new List<string>(tiles.Keys)) {
                    var tile = tiles[id];
                    if (products.TryGetValue(id, out var p) && p.visualMeshVersion == ((CatalogItem)tile.userData).visualMeshVersion) continue;
                    previewed.Remove(tile);
                    tile.RemoveFromHierarchy();
                    tiles.Remove(id);
                }
                foreach (var p in products.Values) {
                    if (tiles.ContainsKey(p.id)) continue;
                    var tile = addCard(p, () => Place(p));
                    tile.SendToBack();
                    tiles.Add(p.id, tile);
                }
                filter();
                if (note.text.StartsWith("판매자 목록", StringComparison.Ordinal)) Status("");
            } catch (Exception e) {
                if (!token.IsCancellationRequested) Status("판매자 목록을 불러올 수 없습니다. " + e.Message);
            } finally { listing = false; }
        }
        async void LoadVisiblePreview() {
            if (previewing || token.IsCancellationRequested) return;
            var scroll = grid.GetFirstAncestorOfType<ScrollView>();
            if (scroll == null) return;
            foreach (var tile in tiles.Values) {
                if (previewed.Contains(tile) || tile.resolvedStyle.display == DisplayStyle.None ||
                    !tile.worldBound.Overlaps(scroll.contentViewport.worldBound)) continue;
                previewed.Add(tile);
                previewing = true;
                try {
                    var item = (CatalogItem)tile.userData;
                    await CacheRegistryProduct(endpoint, item, token);
                    if (tile.panel != null)
                        SetCatalogPicture(tile.Q("picture"), catalogPreviews.FindPlaced(item.Place(), item), true);
                } catch (Exception e) {
                    if (!token.IsCancellationRequested) Debug.LogWarning("Catalog preview: " + e.Message);
                } finally { previewing = false; }
                return;
            }
        }
        grid.schedule.Execute(Refresh).Every(5000);
        grid.schedule.Execute(LoadVisiblePreview).Every(250);
    }

    void RegistryLinkUI()
    {
        string endpoint = RoomRegistrySettings.BaseUrl;
        var input = new TextField { value = productLink, name = "product-link-input" };
        input.AddToClassList("input"); ConfigureLinkInput(input); body.Add(input);
        var search = new Button { text = "링크로 가구 찾기" };
        search.AddToClassList("action"); search.AddToClassList("primary"); body.Add(search);
        var results = Box(body, "link-result");
        CancellationTokenSource active = null;

        void Invalidate()
        {
            var previous = active;
            active = null;
            previous?.Cancel();
        }

        // This control owns the operation. Navigating away cancels placement as well as the download.
        async void Run(Func<CancellationToken, Task> operation)
        {
            Invalidate();
            using var owner = new CancellationTokenSource(TimeSpan.FromSeconds(45));
            active = owner;
            try { await operation(owner.Token); }
            catch (Exception ex) {
                if (active == owner && results.panel != null) {
                    results.Clear();
                    string error = ex is OperationCanceledException ? "시간이 초과되었습니다." :
                        ex is HttpRequestException ? "서버 연결 또는 응답을 확인해 주세요." : ex.Message;
                    Label(results, error + " 다시 조회할 수 있습니다.", "note");
                }
            } finally { if (active == owner) active = null; }
        }

        async Task FetchModel(CatalogItem item, CancellationToken token)
        {
            results.Clear(); Label(results, "3D 모델을 불러오는 중입니다.", "meta");
            await CacheRegistryProduct(endpoint, item, token);
            PlaceCatalogProduct(item);
        }

        async Task Lookup(CancellationToken token)
        {
            string url = productLink.Trim();
            if (url.Length > 4096 || !Uri.TryCreate(url, UriKind.Absolute, out var uri) ||
                (uri.Scheme != "https" && uri.Scheme != "http") || uri.UserInfo.Length != 0)
                throw new InvalidDataException("상품 페이지 링크를 입력해 주세요.");
            results.Clear(); Label(results, "등록 상품을 찾고 있습니다.", "meta");
            endpoint = await SellerEndpoint(token);
            token.ThrowIfCancellationRequested();
            var bytes = await RegistryBytes(endpoint, "/api/products/resolve?url=" + Uri.EscapeDataString(url), null, 1024 * 1024, token);
            token.ThrowIfCancellationRequested();
            var result = JsonUtility.FromJson<RegistryResult>(Encoding.UTF8.GetString(bytes));
            results.Clear();
            if (result?.status == "unregistered") {
                if (string.IsNullOrEmpty(RoomRegistrySettings.BaseUrl)) {
                    var bundled = ProductFromLink(url);
                    if (bundled != null && bundled.HasVisualMesh) { PlaceCatalogProduct(bundled); return; }
                    if (bundled != null) {
                        Action(results, "이 상품을 제원 기반 기본 형상으로 배치", () => PlaceCatalogProduct(bundled));
                        return;
                    }
                }
                Label(results, "등록된 모델이 없습니다.", "note");
                Action(results, "판매자 등록 요청", () => Run(async requestToken => {
                    results.Clear(); Label(results, "등록 요청을 접수하고 있습니다.", "meta");
                    var json = JsonUtility.ToJson(new RegistrationRequest { url = url, requesterId = RegistryRequester() });
                    var reply = await RegistryBytes(endpoint, "/api/requests", json, 16384, requestToken);
                    requestToken.ThrowIfCancellationRequested();
                    var receipt = JsonUtility.FromJson<RegistryResult>(Encoding.UTF8.GetString(reply));
                    if (receipt?.status != "requested") throw new InvalidDataException("등록 요청 접수 상태를 확인할 수 없습니다.");
                    results.Clear(); Label(results, "등록 요청을 접수했습니다.", "note");
                }));
                return;
            }
            if (result?.status != "registered" || result.products == null || result.products.Length == 0)
                throw new InvalidDataException("등록 상품 정보를 읽을 수 없습니다.");
            if (result.products.Length == 1) { await FetchModel(result.products[0], token); return; }
            Label(results, "배치할 상품 옵션을 선택해 주세요.", "note");
            foreach (var item in result.products) {
                string label = item.name + " · " + item.option + " · " + item.widthMm + " × " + item.depthMm + " × " + item.heightMm + " mm";
                Action(results, label, () => Run(t => FetchModel(item, t)));
            }
        }

        input.RegisterValueChangedCallback(e => { Invalidate(); productLink = e.newValue; results.Clear(); });
        input.RegisterCallback<DetachFromPanelEvent>(_ => Invalidate());
        search.clicked += () => Run(Lookup);
    }
}
