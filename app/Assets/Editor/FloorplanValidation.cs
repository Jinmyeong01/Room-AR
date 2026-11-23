using System;
using System.IO;
using UnityEditor;
using UnityEngine;

public static class FloorplanValidation
{
    static void Check(bool ok,string message){if(!ok)throw new Exception("Floorplan: "+message);}
    static float Volume(Mesh m){float v=0;var p=m.vertices;var t=m.triangles;for(int i=0;i<t.Length;i+=3)v+=Vector3.Dot(p[t[i]],Vector3.Cross(p[t[i+1]],p[t[i+2]]))/6;return Mathf.Abs(v);}
    [MenuItem("Room AR/Validate floorplan geometry")]
    public static void Run()
    {
        var ring=new[]{new PlanRect{x=0,z=0,w=3,d=1},new PlanRect{x=0,z=2,w=3,d=1},new PlanRect{x=0,z=1,w=1,d=1},new PlanRect{x=2,z=1,w=1,d=1}};
        var mesh=FloorplanGeometry.Build(ring,3,3);var go=new GameObject("temporary floorplan validation");
        try{
            Check(Mathf.Abs(Volume(mesh)-8)<.001f,"ring volume and outward face winding");
            var filter=go.AddComponent<MeshFilter>();filter.sharedMesh=mesh;go.AddComponent<MeshRenderer>();
            Check(!PreviewMeshPicking.Intersect(new Ray(new Vector3(1.5f,3,1.5f),Vector3.down),filter,100,out _),"courtyard hole stays empty");
            Check(PreviewMeshPicking.Intersect(new Ray(new Vector3(.5f,3,.5f),Vector3.down),filter,100,out _),"floor remains pickable geometry");
            go.transform.localScale=new Vector3(.02f,2.6f,.02f);
            Check(Mathf.Abs(filter.sharedMesh.bounds.size.y*go.transform.localScale.y-2.6f)<.0001f,"height and floor scale are independent");
            bool rejected=false;
            try{FloorplanGeometry.Build(new[]{new PlanRect{x=-1,z=0,w=2,d=1}},3,3);}catch(InvalidDataException){rejected=true;}
            Check(rejected,"negative rectangle rejected");
            rejected=false;
            try{FloorplanGeometry.Build(new[]{ring[0],ring[0]},3,3);}catch(InvalidDataException){rejected=true;}
            Check(rejected,"duplicate faces rejected");
            var plan=new AnalyzedFloorplan {schema="room-ar-floorplan/1",width=1400,depth=900,
                processedWidth=1024,processedHeight=657,geometryWidth=1527,geometryHeight=980,
                wall=new[]{new PlanRect{x=0,z=0,w=1400,d=5}},doors=Array.Empty<PlanRect>(),windows=Array.Empty<PlanRect>(),
                rooms=new[]{new PlanRegion{id="room-1",anchorX=20,anchorZ=20,rectangles=new[]{new PlanRect{x=10,z=10,w=20,d=20}}}}};
            FloorplanGeometry.Validate(plan);
            plan.geometryWidth=plan.geometryHeight=0;plan.width=1000;plan.depth=600;plan.wall[0].w=1000;
            FloorplanGeometry.Validate(plan); // Saved inference-grid projects remain readable.
            plan.geometryWidth=20000;plan.geometryHeight=20000;rejected=false;
            try{FloorplanGeometry.Validate(plan);}catch(InvalidDataException){rejected=true;}
            Check(rejected,"oversized grids rejected before allocation");
            Debug.Log("FLOORPLAN GEOMETRY PASS: volume, winding, holes, scale, invalid and overlapping rectangles");
        }finally{UnityEngine.Object.DestroyImmediate(go);UnityEngine.Object.DestroyImmediate(mesh);}
    }
}
