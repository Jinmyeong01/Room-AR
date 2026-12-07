using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

// Each thumbnail is a rendering of the exact geometry and physical dimensions used in the room.
internal sealed class CatalogPreviewAtlas : IDisposable
{
    [Serializable] sealed class Tile {
        public string id = "", sha256 = "";
        public int widthMm = 0, depthMm = 0, heightMm = 0;
    }
    [Serializable] sealed class Index {
        public int columns = 0, rows = 0;
        public Tile[] items = null;
    }

    Index index;
    Texture2D texture;
    readonly Dictionary<string, int> slots = new Dictionary<string, int>();
    readonly Dictionary<string, Sprite> sprites = new Dictionary<string, Sprite>();
    readonly Dictionary<(string, int, int, int), int> geometrySlots = new();
    readonly Dictionary<(string, int, int, int, string), Sprite> registered = new();
    Material previewMaterial;
    bool loaded;

    public Sprite Find(CatalogItem item)
    {
        if (!item.HasVisualMesh) return null;
        if (!loaded) Load();
        if (texture == null || !slots.TryGetValue(item.id, out int slot)) return null;
        var entry = index.items[slot];
        if (entry.sha256 != item.visualMeshSha256 || entry.widthMm != item.widthMm ||
            entry.depthMm != item.depthMm || entry.heightMm != item.PlacementHeightMm) return null;
        return AtlasSprite(slot);
    }

    Sprite AtlasSprite(int slot)
    {
        string id = index.items[slot].id;
        if (sprites.TryGetValue(id, out var sprite)) return sprite;
        int w = texture.width / index.columns, h = texture.height / index.rows;
        var rect = new Rect((slot % index.columns) * w, (index.rows - 1 - slot / index.columns) * h, w, h);
        sprite = Sprite.Create(texture, rect, new Vector2(.5f, .5f), 100f, 0, SpriteMeshType.FullRect);
        sprite.name = id;
        sprites.Add(id, sprite);
        return sprite;
    }

    public Sprite FindPlaced(FurnitureData item, CatalogItem product)
    {
        if (item == null || product == null || !product.HasVisualMesh) return null;
        if (product.visualMesh != "registry") return Find(product);

        // Old saves may only have the placed dimensions, while new registry
        // instances also retain the seller's original dimensions.
        int width = product.widthMm > 0 ? product.widthMm : Mathf.RoundToInt(item.w * 1000);
        int depth = product.depthMm > 0 ? product.depthMm : Mathf.RoundToInt(item.d * 1000);
        int height = product.PlacementHeightMm > 0 ? product.PlacementHeightMm : Mathf.RoundToInt(item.h * 1000);
        if (width <= 0 || depth <= 0 || height <= 0 || !RegistryMeshCache.ValidHash(product.visualMeshSha256)) return null;
        var key = (product.visualMeshSha256, width, depth, height, product.modelColor);
        if (registered.TryGetValue(key, out var cached)) return cached;
        if (!loaded) Load();
        bool uniform = product.TryGetModelColor(out var swatch);
        if (!uniform && texture != null && geometrySlots.TryGetValue((product.visualMeshSha256, width, depth, height), out int slot)) return AtlasSprite(slot);
        if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null ||
            !FurnitureVisualMeshes.TryLoad(product, out var mesh, out _)) return null;
        if (!previewMaterial) {
            var shader = Resources.Load<Shader>("RegisteredFurniturePreview");
            if (shader == null || !shader.isSupported) return null;
            previewMaterial = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
        }
        try {
            var appearance = FurnitureAppearance.ForMesh(product.visualMeshSha256);
            var sprite = RenderRegistered(mesh, new Vector3(width, height, depth), product.id, appearance, uniform ? swatch : (Color?)null);
            registered.Add(key, sprite);
            return sprite;
        } catch (Exception e) when (e is UnityException || e is InvalidOperationException || e is ArgumentException) {
            // A device without compatible render/readback support still has a
            // usable placement card. Avoid retrying the failed GPU call on every redraw.
            Debug.LogWarning("Registered furniture preview unavailable: " + e.Message);
            registered.Add(key, null);
            return null;
        }
    }

    Sprite RenderRegistered(Mesh mesh, Vector3 dimensions, string name, FurnitureAppearance appearance, Color? modelColor)
    {
        const int side = 128;
        dimensions /= Mathf.Max(dimensions.x, Mathf.Max(dimensions.y, dimensions.z));
        var size = mesh.bounds.size;
        var scale = new Vector3(dimensions.x / size.x, dimensions.y / size.y, dimensions.z / size.z);
        // Use the same front-right, slightly elevated view as the built-in atlas.
        var eye = Quaternion.Euler(22, -32, 0) * Vector3.back;
        var rotation = Quaternion.LookRotation(-eye, Vector3.up);
        var view = Matrix4x4.Scale(new Vector3(1, 1, -1)) * Matrix4x4.TRS(eye * 2, rotation, Vector3.one).inverse;
        float Span(Vector3 axis) => Mathf.Abs(axis.x)*dimensions.x + Mathf.Abs(axis.y)*dimensions.y + Mathf.Abs(axis.z)*dimensions.z;
        float half = .58f * Mathf.Max(Span(rotation * Vector3.right), Span(rotation * Vector3.up));
        var projection = GL.GetGPUProjectionMatrix(Matrix4x4.Ortho(-half, half, -half, half, .1f, 4), true);
        var model = Matrix4x4.Scale(scale) * Matrix4x4.Translate(-mesh.bounds.center);
        previewMaterial.SetMatrix("_PreviewTransform", projection * view * model);
        previewMaterial.SetVector("_NormalScale", new Vector4(1/scale.x, 1/scale.y, 1/scale.z, 0));

        // Render just this mesh. No scene camera, lights or room geometry are touched.
        var previous = RenderTexture.active;
        var target = RenderTexture.GetTemporary(side, side, 24, RenderTextureFormat.ARGB32);
        Texture2D image = null;
        try {
            using var commands = new CommandBuffer { name = "Registered furniture thumbnail" };
            commands.SetRenderTarget(target);
            commands.ClearRenderTarget(true, true, Color.clear);
            var properties = new MaterialPropertyBlock();
            for (int part = 0; part < mesh.subMeshCount; part++) {
                bool sourced = appearance != null && appearance.Colors.Length == mesh.subMeshCount;
                Color swatch = modelColor ?? (sourced ? (Color)appearance.Colors[part] : new Color(.55f, .57f, .53f));
                properties.SetVector("_PreviewSwatch", new Vector4(swatch.r, swatch.g, swatch.b, sourced || modelColor.HasValue ? 1f : 0f));
                commands.DrawMesh(mesh, Matrix4x4.identity, previewMaterial, part, 0, properties);
            }
            Graphics.ExecuteCommandBuffer(commands);
            RenderTexture.active = target;
            image = new Texture2D(side, side, TextureFormat.RGBA32, false) { name = name, wrapMode = TextureWrapMode.Clamp };
            image.ReadPixels(new Rect(0, 0, side, side), 0, 0, false);
            image.Apply(false, true);
            var sprite = Sprite.Create(image, new Rect(0, 0, side, side), new Vector2(.5f,.5f), 100, 0, SpriteMeshType.FullRect);
            sprite.name = name;
            return sprite;
        } catch {
            if (image != null) UnityEngine.Object.Destroy(image);
            throw;
        } finally {
            RenderTexture.active = previous;
            RenderTexture.ReleaseTemporary(target);
        }
    }

    void Load()
    {
        loaded = true;
        var manifest = Resources.Load<TextAsset>("FurniturePreviewIndex");
        var png = Resources.Load<TextAsset>("FurniturePreviewAtlas");
        if (manifest == null || png == null) return;
        index = JsonUtility.FromJson<Index>(manifest.text);
        if (index?.items == null || index.columns < 1 || index.rows < 1 ||
            index.items.Length > index.columns * index.rows) return;
        texture = new Texture2D(2, 2, TextureFormat.RGBA32, false) {
            name = "Furniture catalog previews", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp
        };
        if (!texture.LoadImage(png.bytes, true) || texture.width % index.columns != 0 || texture.height % index.rows != 0) {
            Dispose();
            return;
        }
        for (int i = 0; i < index.items.Length; i++) {
            var tile = index.items[i];
            slots.Add(tile.id, i);
            geometrySlots[(tile.sha256, tile.widthMm, tile.depthMm, tile.heightMm)] = i;
        }
    }

    public void Dispose()
    {
        foreach (var sprite in sprites.Values) UnityEngine.Object.Destroy(sprite);
        sprites.Clear();
        foreach (var sprite in registered.Values) {
            if (sprite == null) continue;
            UnityEngine.Object.Destroy(sprite.texture);
            UnityEngine.Object.Destroy(sprite);
        }
        registered.Clear();
        if (previewMaterial != null) UnityEngine.Object.Destroy(previewMaterial);
        previewMaterial = null;
        slots.Clear();
        geometrySlots.Clear();
        if (texture != null) UnityEngine.Object.Destroy(texture);
        texture = null;
    }
}
