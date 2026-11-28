using System;
using System.Collections.Generic;
using UnityEngine;

[Serializable]
public sealed class ManualOpening
{
    public string kind;
    public int wall;
    public float t, width, height, sill;
}

[Serializable]
public sealed class ManualRoomData
{
    public string presetId = "rect";
    // Normalized bounds allow overall size changes without altering the edited outline.
    public Vector2[] outline;
    public List<ManualOpening> openings = new();
}

public static class ManualRoomGeometry
{
    public static readonly string[] PresetIds = { "rect", "l", "cut", "t", "u", "bevel" };
    public static readonly string[] PresetLabels = { "사각형", "L자형", "모서리 절단형", "T자형", "U자형", "양쪽 사선형" };
    static readonly Vector2[][] presets = {
        new Vector2[] { new(0,0), new(1,0), new(1,1), new(0,1) },
        new Vector2[] { new(0,0), new(1,0), new(1,1), new(.43f,1), new(.43f,.5f), new(0,.5f) },
        new Vector2[] { new(0,0), new(1,0), new(1,.60f), new(.65f,1), new(0,1) },
        new Vector2[] { new(.23f,0), new(.77f,0), new(.77f,.28f), new(1,.28f), new(1,1), new(0,1), new(0,.28f), new(.23f,.28f) },
        new Vector2[] { new(0,0), new(1,0), new(1,1), new(.65f,1), new(.65f,.68f), new(.35f,.68f), new(.35f,1), new(0,1) },
        new Vector2[] { new(0,0), new(1,0), new(1,.61f), new(.72f,1), new(.28f,1), new(0,.61f) }
    };
    const float Margin = .035f;
    const float Epsilon = .00001f;

    public static string PresetId(RoomData room) => room.manualRoom?.presetId ?? "rect";
    public static Vector2[] PresetPoints(string id) => (Vector2[])presets[Mathf.Max(0, Array.IndexOf(PresetIds,id))].Clone();
    public static ManualRoomData Ensure(RoomData room)
    {
        room.manualRoom ??= new ManualRoomData();
        var model = room.manualRoom;
        if (model.outline == null || model.outline.Length < 3) model.outline = PresetPoints(model.presetId);
        model.openings ??= new List<ManualOpening>();
        return model;
    }
    public static List<ManualOpening> Openings(RoomData room) => Ensure(room).openings;
    public static Vector2[] Points(RoomData room)
    {
        var points = room.manualRoom?.outline;
        return Scale(points != null && points.Length >= 3 ? points : presets[0], room.w, room.d);
    }
    static Vector2[] Scale(Vector2[] source, float w, float d) =>
        Array.ConvertAll(source, pt => new Vector2(pt.x*w, pt.y*d));
    static float Cross(Vector2 a, Vector2 b) => a.x*b.y - a.y*b.x;
    static bool Finite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);
    static float Length(Vector2[] p,int i) => Vector2.Distance(p[i],p[(i+1)%p.Length]);
    static Vector2 OnWall(Vector2[] p,int i,float t) => Vector2.Lerp(p[i],p[(i+1)%p.Length],t);
    static float Projection(Vector2 point, Vector2 a, Vector2 b)
    {
        var edge=b-a;
        return Mathf.Clamp01(Vector2.Dot(point-a,edge)/Mathf.Max(Epsilon,edge.sqrMagnitude));
    }
    static bool OnSegment(Vector2 p, Vector2 a, Vector2 b) =>
        Mathf.Abs(Cross(b-a,p-a)) <= Epsilon && Vector2.Dot(p-a,p-b) <= Epsilon;
    static bool Intersects(Vector2 a,Vector2 b,Vector2 c,Vector2 d)
    {
        float ab1=Cross(b-a,c-a), ab2=Cross(b-a,d-a);
        float cd1=Cross(d-c,a-c), cd2=Cross(d-c,b-c);
        return (ab1*ab2 < 0 && cd1*cd2 < 0) || OnSegment(a,c,d) || OnSegment(b,c,d) || OnSegment(c,a,b) || OnSegment(d,a,b);
    }
    public static bool Contains(RoomData room,Vector2 point) => Contains(Points(room),point);
    static bool Contains(Vector2[] p,Vector2 point)
    {
        bool inside=false;
        for(int i=0;i<p.Length;i++) {
            var a=p[i]; var b=p[(i+1)%p.Length];
            if(OnSegment(point,a,b))return true;
            if((a.y>point.y)!=(b.y>point.y) && point.x<(b.x-a.x)*(point.y-a.y)/(b.y-a.y)+a.x)inside=!inside;
        }
        return inside;
    }
    public static bool ContainsFurniture(RoomData room,FurnitureData item)
    {
        var p=Points(room);
        float yaw=item.yaw*Mathf.Deg2Rad;
        var right=new Vector2(Mathf.Cos(yaw),-Mathf.Sin(yaw))*(item.w*.5f);
        var forward=new Vector2(Mathf.Sin(yaw),Mathf.Cos(yaw))*(item.d*.5f);
        var c=new Vector2(item.x,item.z);
        Vector2[] box={c-right-forward,c+right-forward,c+right+forward,c-right+forward};
        foreach(var corner in box)if(!Contains(p,corner))return false;
        // A narrow concave notch can cross a footprint even with all corners inside.
        for(int i=0;i<p.Length;i++) {
            Vector2 a=p[i],b=p[(i+1)%p.Length];
            Vector2 dir=b-a;
            var cuts=new List<float>{0,1};
            for(int j=0;j<4;j++){
                Vector2 s=box[j],t=box[(j+1)%4],e=t-s;
                float det=Cross(dir,e);
                if(Mathf.Abs(det)<Epsilon)continue;
                float u=Cross(s-a,e)/det,v=Cross(s-a,dir)/det;
                if(u>0&&u<1&&v>=0&&v<=1)cuts.Add(u);
            }
            cuts.Sort();
            for(int k=1;k<cuts.Count;k++){
                Vector2 middle=a+dir*((cuts[k-1]+cuts[k])*.5f)-c;
                if(Mathf.Abs(Vector2.Dot(middle,right.normalized))<item.w*.5f-Epsilon &&
                    Mathf.Abs(Vector2.Dot(middle,forward.normalized))<item.d*.5f-Epsilon)return false;
            }
        }
        return true;
    }
    public static Vector2 InteriorPoint(RoomData room)
    {
        var p=Points(room);
        var tris=Triangulate(p);
        var best=p[0];
        float clearance=-1;
        void Consider(Vector2 point) {
            if(!Contains(p,point))return;
            float nearest=float.PositiveInfinity;
            for(int i=0;i<p.Length;i++) {
                var a=p[i];var b=p[(i+1)%p.Length];
                nearest=Mathf.Min(nearest,(point-Vector2.Lerp(a,b,Projection(point,a,b))).sqrMagnitude);
            }
            if(nearest>clearance){clearance=nearest;best=point;}
        }
        Consider(new Vector2(room.w/2,room.d/2));
        for(int i=0;i<tris.Length;i+=3)Consider((p[tris[i]]+p[tris[i+1]]+p[tris[i+2]])/3f);
        for(int i=1;i<10;i++)for(int j=1;j<10;j++)Consider(new Vector2(room.w*i/10,room.d*j/10));
        return best;
    }
    // Ear clipping. Each emitted triangle is counterclockwise in the X/Z plan.
    public static int[] Triangulate(Vector2[] p)
    {
        var remaining=new List<int>(p.Length);
        var result=new List<int>((p.Length-2)*3);
        for(int i=0;i<p.Length;i++)remaining.Add(i);
        while(remaining.Count>2) {
            bool found=false;
            for(int k=0;k<remaining.Count;k++) {
                int a=remaining[(k+remaining.Count-1)%remaining.Count], b=remaining[k], c=remaining[(k+1)%remaining.Count];
                if(Cross(p[b]-p[a],p[c]-p[a])<=Epsilon)continue;
                bool empty=true;
                foreach(int n in remaining){
                    if(n==a||n==b||n==c)continue;
                    if(Cross(p[b]-p[a],p[n]-p[a])>=-Epsilon && Cross(p[c]-p[b],p[n]-p[b])>=-Epsilon &&
                        Cross(p[a]-p[c],p[n]-p[c])>=-Epsilon) {empty=false;break;}
                }
                if(!empty)continue;
                result.Add(a);result.Add(b);result.Add(c);remaining.RemoveAt(k);found=true;break;
            }
            if(!found)return Array.Empty<int>();
        }
        return result.ToArray();
    }
    static bool Valid(Vector2[] p)
    {
        for(int i=0;i<p.Length;i++) {
            if(!Finite(p[i].x)||!Finite(p[i].y)||Length(p,i)<.08f)return false;
            for(int j=i+2;j<p.Length;j++) {
                if(i==0 && j==p.Length-1)continue;
                if(Intersects(p[i],p[(i+1)%p.Length],p[j],p[(j+1)%p.Length]))return false;
            }
        }
        return Triangulate(p).Length==(p.Length-2)*3;
    }

    static ManualOpening Copy(ManualOpening o) =>
        new ManualOpening {kind=o.kind,wall=o.wall,t=o.t,width=o.width,height=o.height,sill=o.sill};
    static void FitHeight(ManualOpening o,float ceiling)
    {
        o.height=Mathf.Clamp(o.height,.1f,ceiling);
        o.sill=o.kind=="door" ? 0 : Mathf.Clamp(o.sill,0,ceiling-o.height);
    }
    // Pick the nearest available center on this wall, including corner clearance.
    static bool FitOnWall(List<ManualOpening> openings,ManualOpening ignore,int wall,float length,float width,float desired,out float t)
    {
        float half=width/2, lo=half+Margin, hi=length-lo;
        t=0;
        if(lo>hi+Epsilon)return false;
        var others=openings.FindAll(o=>o!=ignore && o.wall==wall);
        others.Sort((a,b)=>a.t.CompareTo(b.t));
        float best=float.PositiveInfinity, center=0, target=desired*length;
        void Consider(float min,float max) {
            if(max<min-Epsilon)return;
            float v=Mathf.Clamp(target,min,Mathf.Max(min,max)),delta=Mathf.Abs(v-target);
            if(delta<best){best=delta;center=v;}
        }
        foreach(var other in others) {
            float gap=(width+other.width)/2+Margin, at=other.t*length;
            Consider(lo,Mathf.Min(hi,at-gap));
            lo=Mathf.Max(lo,at+gap);
        }
        Consider(lo,hi);
        t=center/length;
        return !float.IsPositiveInfinity(best);
    }
    static bool Place(Vector2[] p,List<ManualOpening> openings,ManualOpening item,Vector2 target,int onlyWall=-1)
    {
        float best=float.PositiveInfinity, bestT=0;int bestWall=-1;
        for(int i=0;i<p.Length;i++) {
            if(onlyWall>=0 && i!=onlyWall)continue;
            float desired=Projection(target,p[i],p[(i+1)%p.Length]);
            if(!FitOnWall(openings,item,i,Length(p,i),item.width,desired,out var center))continue;
            float distance=(target-OnWall(p,i,center)).sqrMagnitude;
            if(distance<best){best=distance;bestWall=i;bestT=center;}
        }
        if(bestWall<0)return false;
        item.wall=bestWall;item.t=bestT;return true;
    }
    static bool Refit(RoomData room,Vector2[] p,float height,bool project,out List<ManualOpening> placed)
    {
        var original=Points(room);
        placed=new List<ManualOpening>();
        foreach(var source in Openings(room)) {
            var o=Copy(source);
            FitHeight(o,height);
            var point=OnWall(project?original:p,o.wall,o.t);
            if(!Place(p,placed,o,point,project?-1:o.wall))return false;
            placed.Add(o);
        }
        return true;
    }
    public static bool SetPreset(RoomData room,string id)
    {
        if(Array.IndexOf(PresetIds,id)<0)return false;
        var model=Ensure(room);
        if(model.presetId==id)return true;
        var outline=PresetPoints(id);
        if(!Refit(room,Scale(outline,room.w,room.d),room.h,true,out var openings))return false;
        model.presetId=id;model.outline=outline;model.openings=openings;return true;
    }
    public static void RotateRoom(RoomData room)
    {
        var model = Ensure(room);
        for (int i = 0; i < model.outline.Length; i++) {
            Vector2 vertex = model.outline[i];
            model.outline[i] = new Vector2(vertex.y, 1f - vertex.x);
        }
        float oldWidth = room.w;
        room.w = room.d;
        room.d = oldWidth;
        foreach (var item in room.furniture) {
            float oldX = item.x;
            item.x = item.z;
            item.z = oldWidth - oldX;
            item.yaw = Mathf.Repeat(item.yaw + 90f, 360f);
        }
        // This rotation keeps winding and vertex order, so each opening keeps its wall and t.
    }
    public static void MirrorRoom(RoomData room)
    {
        var model = Ensure(room);
        var mirrored = new Vector2[model.outline.Length];
        for (int i = 0; i < mirrored.Length; i++) {
            Vector2 vertex = model.outline[i];
            // Reverse traversal after reflection to keep the interior on the left.
            mirrored[(mirrored.Length - i) % mirrored.Length] = new Vector2(1f - vertex.x, vertex.y);
        }
        model.outline = mirrored;
        foreach (var o in model.openings) {
            o.wall = mirrored.Length - 1 - o.wall;
            o.t = 1f - o.t;
        }
        foreach (var item in room.furniture) {
            item.x = room.w - item.x;
            item.yaw = Mathf.Repeat(-item.yaw, 360f);
        }
    }

    public static bool Resize(RoomData room,float width,float depth,float height)
    {
        if(!Finite(width)||!Finite(depth)||!Finite(height))return false;
        width=Mathf.Clamp(width,.5f,100);depth=Mathf.Clamp(depth,.5f,100);height=Mathf.Clamp(height,.5f,20);
        var model=Ensure(room);
        var points=Scale(model.outline,width,depth);
        if(!Valid(points)||!Refit(room,points,height,false,out var openings))return false;
        room.w=width;room.d=depth;room.h=height;model.openings=openings;return true;
    }
    public static bool MoveWall(RoomData room,int wall,float outwardMetres)
    {
        var p=Points(room);int n=p.Length;
        if(wall<0||wall>=n||!Finite(outwardMetres))return false;
        int next=(wall+1)%n;
        Vector2 a=p[wall],b=p[next],edge=(b-a).normalized, normal=new Vector2(edge.y,-edge.x);
        var prev=(a-p[(wall+n-1)%n]).normalized;
        var after=(p[(next+1)%n]-b).normalized;
        // The two adjacent wall lines stay in place, including on clipped corners.
        float beforeDot=Vector2.Dot(normal,prev),afterDot=Vector2.Dot(normal,after);
        if(Mathf.Abs(beforeDot)<.001f||Mathf.Abs(afterDot)<.001f)return false;
        p[wall]=a+prev*(outwardMetres/beforeDot);
        p[next]=b+after*(outwardMetres/afterDot);
        if(Vector2.Dot(p[next]-p[wall],edge)<=0 || Vector2.Dot(p[wall]-p[(wall+n-1)%n],prev)<=0 ||
            Vector2.Dot(p[(next+1)%n]-p[next],after)<=0 || !Valid(p))return false;
        Vector2 min=p[0],max=p[0];
        foreach(var pt in p){min=Vector2.Min(min,pt);max=Vector2.Max(max,pt);}
        var size=max-min;
        if(size.x<.5f||size.y<.5f||size.x>100||size.y>100)return false;
        if(!Refit(room,p,room.h,false,out var openings))return false;
        var model=Ensure(room);model.outline=Array.ConvertAll(p,pt=>new Vector2((pt.x-min.x)/size.x,(pt.y-min.y)/size.y));
        room.w=size.x;room.d=size.y;model.openings=openings;
        foreach(var f in room.furniture){f.x-=min.x;f.z-=min.y;}
        return true;
    }
    public static int AddOpening(RoomData room,string kind,int wall=-1)
    {
        if(kind!="door" && kind!="window")return -1;
        var p=Points(room);var openings=Openings(room);
        if(wall>=p.Length)return -1;
        var o=new ManualOpening {kind=kind,width=kind=="door"?.85f:1.2f,height=kind=="door"?2f:1.05f,sill=kind=="door"?0:.85f};
        FitHeight(o,room.h);
        // Prefer the selected wall. Without a selection start at the longest side.
        int preferred=wall;
        if(preferred<0){preferred=0;for(int i=1;i<p.Length;i++)if(Length(p,i)>Length(p,preferred))preferred=i;}
        if(!Place(p,openings,o,OnWall(p,preferred,.5f),preferred) &&
            (wall>=0||!Place(p,openings,o,OnWall(p,preferred,.5f))))return -1;
        openings.Add(o);return openings.Count-1;
    }
    public static bool MoveOpening(RoomData room,int index,Vector2 point)
    {
        var openings=Openings(room);
        return index>=0 && index<openings.Count && Finite(point.x) && Finite(point.y) &&
            Place(Points(room),openings,openings[index],point);
    }
    public static bool SetOpeningSize(RoomData room,int index,float width,float height,float sill)
    {
        var openings=Openings(room);var p=Points(room);
        if(index<0||index>=openings.Count||!Finite(width)||!Finite(height)||!Finite(sill)||width<.1f||height<.1f)return false;
        var o=openings[index];
        width=Mathf.Min(width,Length(p,o.wall)-2*Margin);
        if(width<.1f||!FitOnWall(openings,o,o.wall,Length(p,o.wall),width,o.t,out float center))return false;
        o.width=width;o.t=center;o.height=height;o.sill=sill;FitHeight(o,room.h);return true;
    }
    public static void RemoveOpening(RoomData room,int index)
    {
        var openings=Openings(room);
        if(index>=0 && index<openings.Count)openings.RemoveAt(index);
    }
}
