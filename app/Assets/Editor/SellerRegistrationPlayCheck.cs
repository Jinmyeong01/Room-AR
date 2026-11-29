#if UNITY_EDITOR_OSX
using System;
using System.Collections;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

public static partial class LightweightMeshPlayCheck
{
    [Serializable] class SellerSnapshot {
        public string id, source, name, type, option, measurementSource, visualMeshSha256;
        public string[] photos;
        public int widthMm, depthMm, heightMm;
    }
    [Serializable] class BuyerModels { public CatalogItem[] products; }

    static IEnumerator CheckLocalSellerRegistration()
    {
        var folder = Path.Combine(Path.GetTempPath(), "roomar-seller-check-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try {
            var start = Invoke<Task<string>>("LocalSellerEndpoint", CancellationToken.None, Path.Combine(folder, "catalog.sqlite3"));
            while (!start.IsCompleted) yield return null;
            string url = start.GetAwaiter().GetResult();
            var check = ExerciseSellerRegistration(url, Get<string>("localSellerKey"));
            while (!check.IsCompleted) yield return null;
            string product = check.GetAwaiter().GetResult();
            Require(product == "LINNMON/ADILS table, white" || product.Contains("LINNMON"),
                "Seller service imports measured option, keeps draft private and publishes exact mesh and AR archive for buyer lookup");
        } finally {
            Invoke<object>("CloseSellerService");
            Directory.Delete(folder,true);
        }
    }

    static async Task<string> ExerciseSellerRegistration(string endpoint, string key)
    {
        using var api = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseProxy = false }) {
            BaseAddress = new Uri(endpoint), Timeout = TimeSpan.FromSeconds(15)
        };
        async Task<string> Post(string route, string json) {
            using var req = new HttpRequestMessage(HttpMethod.Post, "/api/seller/" + route);
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
            req.Content = new StringContent(json, Encoding.UTF8, "application/json");
            using var res = await api.SendAsync(req);
            res.EnsureSuccessStatusCode();
            return await res.Content.ReadAsStringAsync();
        }
        string source = Product("DESK-001").source;
        string lookup = "/api/products/resolve?url=" + Uri.EscapeDataString(source);
        var info = JsonUtility.FromJson<SellerSnapshot>(await Post("inspect", "{\"url\":\"" + source + "\"}"));
        if (info.widthMm != 1000 || info.depthMm != 600 || info.heightMm != 740 || info.photos.Length == 0)
            throw new InvalidDataException("Incorrect imported option/dimensions");
        info.measurementSource = "snapshot";
        var draft = JsonUtility.FromJson<SellerSnapshot>(await Post("drafts", JsonUtility.ToJson(info)));
        var mesh = JsonUtility.FromJson<SellerSnapshot>(await Post("demo-mesh/" + draft.id, "{}"));
        var hidden = JsonUtility.FromJson<BuyerModels>(await api.GetStringAsync(lookup));
        if (hidden.products.Length != 0) throw new InvalidDataException("Draft visible to buyer");
        await Post("drafts/" + draft.id + "/approve", "{\"visualMeshSha256\":\"" + mesh.visualMeshSha256 + "\"}");
        var published = JsonUtility.FromJson<BuyerModels>(await api.GetStringAsync(lookup)).products;
        if (published.Length != 1 || published[0].option != info.option || published[0].widthMm != info.widthMm ||
            published[0].visualMeshSha256 != mesh.visualMeshSha256) throw new InvalidDataException("Wrong published product");
        byte[] asset = await api.GetByteArrayAsync(published[0].meshUrl);
        VisualMeshBinary.Read(asset);
        byte[] ar = await api.GetByteArrayAsync("/api/products/" + published[0].id + "/model.usdz");
        if (ar.Length < 8 || ar[0] != 'P' || ar[1] != 'K') throw new InvalidDataException("Missing published AR model");
        return published[0].name;
    }
}
#endif
