using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

// A stencil mask for the visible furniture keeps the shifted silhouette outside the
// original surface, including the openings between chair legs. These render-only
// draws never become colliders, selectable geometry, or exported AR triangles.
public static class FurnitureSelectionOutline
{
    static readonly List<MeshFilter> filters = new();
    static readonly List<Renderer> renderers = new();
    static Transform lastModel;
    static Material mask, edge;
    static MaterialPropertyBlock[] offsets;

    static bool Prepare()
    {
        if (mask != null) return true;
        var shader = Resources.Load<Shader>("FurnitureSelection");
        if (shader == null || !shader.isSupported) return false;
        mask = new Material(shader) { name = "Furniture silhouette mask", renderQueue = 2980, hideFlags = HideFlags.HideAndDontSave };
        mask.SetInt("_ColorMask", 0);
        mask.SetInt("_StencilTest", (int)CompareFunction.Always);
        mask.SetInt("_StencilPass", (int)StencilOp.Replace);
        edge = new Material(shader) { name = "Furniture selection edge", renderQueue = 2981, hideFlags = HideFlags.HideAndDontSave };
        edge.SetInt("_ColorMask", (int)ColorWriteMask.All);
        edge.SetInt("_StencilTest", (int)CompareFunction.NotEqual);
        edge.SetInt("_StencilPass", (int)StencilOp.Keep);
        var directions = new[] { Vector2.left, Vector2.right, Vector2.up, Vector2.down };
        offsets = new MaterialPropertyBlock[directions.Length];
        for (int i = 0; i < directions.Length; i++) {
            offsets[i] = new MaterialPropertyBlock();
            offsets[i].SetVector("_OutlineOffset", (Vector4)(directions[i] * 2.5f));
        }
        return true;
    }

    public static void Draw(Transform model, Camera camera)
    {
        if (model == null || camera == null || !camera.enabled || !model.gameObject.activeInHierarchy || !Prepare()) return;
        if (lastModel != model) {
            lastModel = model;
            model.GetComponentsInChildren(false, filters);
            renderers.Clear();
            foreach (var filter in filters) renderers.Add(filter.GetComponent<Renderer>());
        }
        for (int i = 0; i < filters.Count; i++) {
            var filter = filters[i];
            var renderer = renderers[i];
            if (renderer == null || !renderer.enabled || filter.sharedMesh == null) continue;
            var mesh = filter.sharedMesh;
            var matrix = filter.transform.localToWorldMatrix;
            var bounds = renderer.bounds;
            bounds.Expand(.15f);
            var pass = new RenderParams(mask) {
                camera = camera, layer = filter.gameObject.layer, worldBounds = bounds,
                shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false, lightProbeUsage = LightProbeUsage.Off
            };
            for (int sub = 0; sub < mesh.subMeshCount; sub++)
                Graphics.RenderMesh(pass, mesh, sub, matrix);
            pass.material = edge;
            foreach (var offset in offsets) {
                pass.matProps = offset;
                for (int sub = 0; sub < mesh.subMeshCount; sub++)
                    Graphics.RenderMesh(pass, mesh, sub, matrix);
            }
        }
    }

    public static void Clear()
    {
        filters.Clear(); renderers.Clear(); lastModel = null;
        foreach (var m in new[] { mask, edge }) {
            if (m == null) continue;
            if (Application.isPlaying) Object.Destroy(m); else Object.DestroyImmediate(m);
        }
        mask = null; edge = null; offsets = null;
    }
}

public partial class RoomPrototype
{
    void LateUpdate()
    {
        var item = SelectedFurniture;
        if (item == null || item.removed || FurnitureWarning(item)) return;
        if (EditableRoomPreview) FurnitureSelectionOutline.Draw(ModelFor(item), cam);
        else if ((screen == 8 && ARCanEdit) || (ShowingSingleFurniture && ar.HasSingleAnchor))
            FurnitureSelectionOutline.Draw(ModelFor(item), ar.Camera);
    }
}
