using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

public static class FurnitureVisualMeshes
{
    static readonly Dictionary<string, Mesh> cache = new Dictionary<string, Mesh>();
    static readonly Dictionary<string, string> failures = new Dictionary<string, string>();

    public static byte[] ReadSource(CatalogItem product)
    {
        byte[] bytes;
        if (product.visualMesh == "registry") {
            bytes = RegistryMeshCache.Read(Application.persistentDataPath, product.visualMeshSha256);
        } else {
            if (!product.visualMesh.StartsWith("FurnitureMeshes/", StringComparison.Ordinal) || product.visualMesh.Contains(".."))
                throw new InvalidOperationException("Invalid resource path");
            var asset = Resources.Load<TextAsset>(product.visualMesh);
            if (asset == null) throw new InvalidOperationException("Mesh resource missing: " + product.visualMesh);
            bytes = asset.bytes;
        }
        RegistryMeshCache.Verify(bytes, product.visualMeshSha256);
        return bytes;
    }

    public static bool TryLoad(CatalogItem product, out Mesh mesh, out string error)
    {
        mesh = null; error = null;
        if (product == null || !product.HasVisualMesh) return false;
        string key = product.visualMesh + ":" + product.visualMeshSha256;
        if (cache.TryGetValue(key, out mesh) && mesh != null) return true;
        if (failures.TryGetValue(key, out error)) return false;
        try {
            byte[] bytes = ReadSource(product);
            var raw = VisualMeshBinary.Read(bytes);
            var vertices = new Vector3[raw.VertexCount];
            Vector3 min = new Vector3(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity);
            Vector3 max = new Vector3(float.NegativeInfinity, float.NegativeInfinity, float.NegativeInfinity);
            for (int i = 0; i < vertices.Length; i++) {
                vertices[i] = new Vector3(raw.Coordinates[i*3], raw.Coordinates[i*3+1], raw.Coordinates[i*3+2]);
                min = Vector3.Min(min, vertices[i]); max = Vector3.Max(max, vertices[i]);
            }
            // Bottom-centre pivot: all instance positions continue to mean floor X/Z.
            var pivot = new Vector3((min.x+max.x)*.5f, min.y, (min.z+max.z)*.5f);
            for (int i = 0; i < vertices.Length; i++) vertices[i] -= pivot;
            mesh = new Mesh { name = product.id + " visual", indexFormat = vertices.Length > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            mesh.vertices = vertices; mesh.triangles = raw.Indices;
            mesh.RecalculateNormals(); mesh.RecalculateBounds();
            cache[key] = mesh;
            return true;
        } catch (Exception ex) {
            if (mesh != null) Release(mesh);
            mesh = null; error = ex.Message;
            if (product.visualMesh != "registry") failures[key] = error;
            Debug.LogWarning("Furniture visual mesh unavailable: " + error);
            return false;
        }
    }

    public static bool TryAttach(Transform parent, FurnitureData furniture, CatalogItem product, Material material, Color color, out string error)
    {
        if (!TryLoad(product, out var mesh, out error)) return false;
        var g = new GameObject("Visual mesh");
        g.transform.SetParent(parent, false);
        var size = mesh.bounds.size;
        g.transform.localScale = new Vector3(furniture.w / size.x, furniture.h / size.y, furniture.d / size.z);
        g.AddComponent<MeshFilter>().sharedMesh = mesh;
        var renderer = g.AddComponent<MeshRenderer>();
        ApplyMaterial(renderer, material, color);
        // Intentionally no Collider, Rigidbody or collision proxy.
        return true;
    }

    public static void ApplyMaterial(Renderer renderer, Material material, Color color)
    {
        renderer.sharedMaterial = material;
        SetTint(renderer, color);
    }
    static MaterialPropertyBlock tintProperties;
    public static void SetTint(Renderer renderer, Color color)
    {
        tintProperties ??= new MaterialPropertyBlock();
        renderer.GetPropertyBlock(tintProperties);
        tintProperties.SetColor("_BaseColor", color); // URP
        tintProperties.SetColor("_Color", color); // Built-in compatibility
        renderer.SetPropertyBlock(tintProperties);
    }
    static void Release(UnityEngine.Object value)
    {
        if (Application.isPlaying) UnityEngine.Object.Destroy(value); else UnityEngine.Object.DestroyImmediate(value);
    }
    public static void ClearCache()
    {
        foreach (var mesh in cache.Values) if (mesh != null) Release(mesh);
        cache.Clear(); failures.Clear();
    }
}
