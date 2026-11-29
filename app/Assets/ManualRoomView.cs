using System.Collections.Generic;
using UnityEngine;

// The preview owns its two generated meshes. All wall, door and window pieces
// share a unit mesh and the app's furniture material.
public sealed class ManualRoomView : MonoBehaviour
{
    Mesh floorMesh, unitBox;
    Material material;
    readonly List<Transform> walls = new();
    float sillScale;
    const float WallThickness=.085f;
    static readonly Color FloorColor=new(.77f,.68f,.54f);
    static readonly Color WallColor=new(.84f,.85f,.81f);
    static readonly Color TrimColor=new(.62f,.65f,.59f);
    static readonly Color DoorColor=new(.64f,.43f,.29f);
    static readonly Color WindowColor=new(.37f,.60f,.67f);

    public static ManualRoomView Build(Transform parent,RoomData room,Material material)
    {
        var shell=new GameObject("Manual room");
        shell.transform.SetParent(parent,false);
        var view=shell.AddComponent<ManualRoomView>();
        view.material=material;
        var p=ManualRoomGeometry.Points(room);
        view.MakeFloor(p);
        view.unitBox=FloorplanGeometry.Build(new[]{new PlanRect{w=1,d=1}},1,1);
        view.unitBox.name="Manual room unit box";
        view.sillScale = Mathf.Min(1f, .12f / Mathf.Max(.01f, room.h));
        for(int i=0;i<p.Length;i++){
            var delta=p[(i+1)%p.Length]-p[i];
            var edge=delta.normalized;
            var wall=new GameObject("Wall "+(i+1)).transform;
            wall.SetParent(shell.transform,false);
            wall.localPosition=new Vector3(p[i].x,0,p[i].y);
            wall.localRotation=Quaternion.LookRotation(new Vector3(-edge.y,0,edge.x),Vector3.up);
            view.MakeWall(wall,room,i,delta.magnitude);
            view.walls.Add(wall);
        }
        return view;
    }

    public void UpdateCutaway(Vector3 towardCamera, bool overhead)
    {
        foreach (var wall in walls) {
            // Wall forward points into the room. Lower the near walls as the
            // orthographic camera orbits, leaving the underlying room data intact.
            bool near = !overhead && Vector3.Dot(wall.forward, towardCamera) < 0;
            var scale = new Vector3(1, near ? sillScale : 1, 1);
            if (wall.localScale != scale) wall.localScale = scale;
        }
    }
    void MakeFloor(Vector2[] p)
    {
        var vertices=new Vector3[p.Length];
        for(int i=0;i<p.Length;i++)vertices[i]=new Vector3(p[i].x,-.003f,p[i].y);
        var triangles=ManualRoomGeometry.Triangulate(p);
        for(int i=0;i<triangles.Length;i+=3)(triangles[i+1],triangles[i+2])=(triangles[i+2],triangles[i+1]);
        floorMesh=new Mesh{name="Manual room floor",vertices=vertices,triangles=triangles};
        floorMesh.RecalculateNormals();floorMesh.RecalculateBounds();
        Part(transform,"Floor",floorMesh,FloorColor);
    }
    void MakeWall(Transform wall,RoomData room,int side,float length)
    {
        float top=room.h;
        var openings=room.manualRoom?.openings;
        var ordered=new List<int>();
        if(openings!=null)
            for(int i=0;i<openings.Count;i++)if(openings[i].wall==side)ordered.Add(i);
        ordered.Sort((a,b)=>openings[a].t.CompareTo(openings[b].t));
        float previous=0;
        foreach(int index in ordered){
            var o=openings[index];float start=o.t*length-o.width/2,end=start+o.width;
            Panel(wall,previous,start,0,top);
            Panel(wall,start,end,0,Mathf.Min(o.sill,top));
            Panel(wall,start,end,o.sill+o.height,top);
            MakeOpening(wall,o,index,o.t*length);
            previous=end;
        }
        Panel(wall,previous,length,0,top);
    }
    void Panel(Transform wall,float a,float b,float y0,float y1)
    {
        if(b-a<=.001f||y1-y0<=.001f)return;
        Box(wall,"Wall panel",a,y0,-WallThickness,b-a,y1-y0,WallThickness,WallColor);
    }
    void MakeOpening(Transform wall,ManualOpening o,int index,float center)
    {
        bool door=o.kind=="door";
        var holder=new GameObject((door?"Door ":"Window ")+(index+1)).transform;
        holder.SetParent(wall,false);holder.localPosition=new Vector3(center,o.sill,0);
        float left=-o.width*.5f, right=o.width*.5f, frame=Mathf.Min(.047f,Mathf.Min(o.width,o.height)*.12f);
        var color=door?DoorColor:WindowColor;
        float thickness=WallThickness+.015f;
        Box(holder,"Left frame",left,0,-WallThickness,frame,o.height,thickness,color);
        Box(holder,"Right frame",right-frame,0,-WallThickness,frame,o.height,thickness,color);
        Box(holder,"Upper frame",left,o.height-frame,-WallThickness,o.width,frame,thickness,color);
        if(door){
            Box(holder,"Door leaf",left+frame,0,-.048f,o.width-2*frame,o.height-frame,.025f,DoorColor*.90f);
            Box(holder,"Handle",right-2.2f*frame,o.height*.48f,-.02f,frame,.028f,.05f,TrimColor);
            return;
        }
        Box(holder,"Window sill",left,0,-WallThickness,o.width,frame,thickness+.028f,WindowColor);
        Box(holder,"Mullion",-frame*.28f,frame,-.055f,frame*.56f,o.height-2*frame,.035f,WindowColor);
    }
    Transform Part(Transform parent,string label,Mesh mesh,Color color)
    {
        var part=new GameObject(label);
        part.transform.SetParent(parent,false);
        part.AddComponent<MeshFilter>().sharedMesh=mesh;
        FurnitureVisualMeshes.ApplyMaterial(part.AddComponent<MeshRenderer>(),material,color);
        return part.transform;
    }
    void Box(Transform parent,string label,float x,float y,float z,float w,float h,float d,Color color)
    {
        var part=Part(parent,label,unitBox,color);
        part.localPosition=new Vector3(x,y,z);part.localScale=new Vector3(w,h,d);
    }
    void OnDestroy()
    {
        if(Application.isPlaying) {
            if(floorMesh!=null)Destroy(floorMesh);
            if(unitBox!=null)Destroy(unitBox);
        } else {
            if(floorMesh!=null)DestroyImmediate(floorMesh);
            if(unitBox!=null)DestroyImmediate(unitBox);
        }
    }
}
