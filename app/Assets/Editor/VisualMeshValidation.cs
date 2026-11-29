using System;
using System.Linq;
using UnityEditor;
using UnityEngine;

public static class VisualMeshValidation
{
    static void Check(bool ok, string text) { if (!ok) throw new Exception("Visual mesh check failed: " + text); }
    [MenuItem("Room AR/Validate lightweight mesh integration")]
    public static void Run()
    {
        var catalog=JsonUtility.FromJson<CatalogList>(Resources.Load<TextAsset>("FurnitureCatalog").text).products;
        var root=new GameObject("Visual Mesh Validation Temporary");
        try {
            var material=Resources.Load<Material>("FurnitureMaterial");
            Check(material!=null,"existing URP material");
            var meshes = catalog.Where(p => p.HasVisualMesh).ToArray();
            Check(new[] { "의자", "책상", "침대", "옷장" }.All(kind => meshes.Count(p => p.type == kind) >= 15), "fifteen individual models per category");
            Check(meshes.Select(p => p.visualMeshSha256).Distinct().Count() == meshes.Length, "distinct mesh content per model");
            Check(meshes.Where(p => p.group == "공개 디자인").All(p => !string.IsNullOrEmpty(p.modelCredit)), "design attribution");
            foreach(var product in catalog.Where(p=>p.HasVisualMesh)) {
                var furniture=product.Place(); furniture.x=1.2f;furniture.z=.8f;furniture.yaw=37;
                var original=JsonUtility.ToJson(furniture);
                var instance=new GameObject(product.id);instance.transform.SetParent(root.transform,false);
                instance.transform.localPosition=new Vector3(furniture.x,0,furniture.z);
                instance.transform.localRotation=Quaternion.Euler(0,furniture.yaw,0);
                Check(FurnitureVisualMeshes.TryAttach(instance.transform,furniture,product,material,Color.white,out var error),product.id+": "+error);
                var visual=instance.transform.GetChild(0);
                var mesh=visual.GetComponent<MeshFilter>().sharedMesh;
                var size=Vector3.Scale(mesh.bounds.size,visual.localScale);
                Check(Vector3.Distance(size,new Vector3(furniture.w,furniture.h,furniture.d))<.00001f,"metre dimensions "+product.id);
                Check(Mathf.Abs(mesh.bounds.min.y)<.00001f&&Mathf.Abs(mesh.bounds.center.x)<.00001f&&Mathf.Abs(mesh.bounds.center.z)<.00001f,"bottom centre pivot "+product.id);
                Check(Quaternion.Angle(visual.rotation,instance.transform.rotation)<.001f,"rotation inheritance");
                Check(instance.GetComponentsInChildren<Collider>().Length==0&&instance.GetComponentsInChildren<Rigidbody>().Length==0,"visual only");
                Check(FurnitureVisualMeshes.TryLoad(product,out var shared,out _)&&shared==mesh,"shared mesh reuse");
                Check(JsonUtility.ToJson(furniture)==original,"geometry does not overwrite placement state");
                var loaded=JsonUtility.FromJson<FurnitureData>(original);
                Check(loaded.catalogId==product.id&&loaded.x==1.2f&&loaded.z==.8f&&loaded.yaw==37,"save/load identity and pose");
                // A second instance can use another size without mutating the shared mesh.
                loaded.w*=1.5f;
                var resized=new GameObject("Resized");resized.transform.SetParent(root.transform,false);
                Check(FurnitureVisualMeshes.TryAttach(resized.transform,loaded,product,material,Color.white,out _),"second instance");
                Check(resized.GetComponentInChildren<MeshFilter>().sharedMesh==mesh,"shared geometry, independent scale");
            }
            Debug.Log($"VISUAL MESH PASS: {meshes.Length} resources, dimensions, floor pivots, rotations, persistence, mesh reuse, no colliders.");
        } finally { UnityEngine.Object.DestroyImmediate(root); }
    }
}
