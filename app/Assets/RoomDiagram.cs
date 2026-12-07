using UnityEngine;
using UnityEngine.UIElements;

// Orthographic room diagram. X and Z use the same drawing scale.
public sealed class RoomDiagram : VisualElement
{
    readonly RoomData room;
    readonly string item;
    readonly FurnitureData placedItem;
    readonly bool furnished;
    public RoomDiagram(RoomData room, bool furnished = true)
    {
        this.room = room;
        this.furnished = furnished;
        Init();
    }
    public RoomDiagram(FurnitureData item) { placedItem = item; this.item = item.type ?? ""; Init(); }
    public RoomDiagram(string item) { this.item = item; Init(); }
    void Init()
    {
        pickingMode = PickingMode.Ignore;
        generateVisualContent += Draw;
        AddToClassList(item == null ? "room-diagram" : "item-diagram");
    }
    void Draw(MeshGenerationContext context)
    {
        var area = contentRect;
        if (area.width < 2 || area.height < 2) return;
        var pen = context.painter2D;
        bool single = item != null;
        float w = single ? placedItem?.w ?? 1.4f : Mathf.Max(.5f, room.w);
        float d = single ? placedItem?.d ?? .95f : Mathf.Max(.5f, room.d);
        float wall = single ? placedItem?.h ?? .95f : Mathf.Min(w,d)*.34f;
        float scale = Mathf.Min(area.width*.83f / ((w+d)*.82f), area.height*.79f / ((w+d)*.32f+wall));
        Vector2 P(float x,float z,float y) => new Vector2(area.center.x + ((x-w/2)-(z-d/2))*.82f*scale,area.center.y + (((x-w/2)+(z-d/2))*.32f-y+wall*.5f)*scale);
        void Face(Color color, params Vector2[] v) {
            pen.fillColor=color; pen.BeginPath(); pen.MoveTo(v[0]);
            for(int i=1;i<v.Length;i++) pen.LineTo(v[i]);
            pen.ClosePath(); pen.Fill();
        }
        Color C(byte r,byte g,byte b) => new Color32(r,g,b,255);
        if (!single && room.roomInput != "plan" && room.manualRoom != null) {
            var polygon = ManualRoomGeometry.Points(room);
            var floor = System.Array.ConvertAll(polygon, v => P(v.x, v.y, 0));
            Face(C(235,218,191), floor);
            for (int i = 0; i < polygon.Length; ++i) {
                var a = polygon[i];
                var b = polygon[(i + 1) % polygon.Length];
                if (b.y - a.y >= b.x - a.x) continue;
                Face(C(192,211,198), P(a.x,a.y,0), P(b.x,b.y,0), P(b.x,b.y,wall), P(a.x,a.y,wall));
            }
            foreach (var opening in ManualRoomGeometry.Openings(room)) {
                if (opening.wall < 0 || opening.wall >= polygon.Length) continue;
                var a = polygon[opening.wall];
                var b = polygon[(opening.wall + 1) % polygon.Length];
                var middle = Vector2.Lerp(a, b, opening.t);
                var half = (b-a).normalized * (opening.width * .5f);
                pen.strokeColor = opening.kind == "door" ? C(145,95,57) : C(75,131,145);
                pen.lineWidth = 2;
                pen.BeginPath(); pen.MoveTo(P(middle.x-half.x,middle.y-half.y,0));
                pen.LineTo(P(middle.x+half.x,middle.y+half.y,0)); pen.Stroke();
            }
        } else if (!single) {
            Face(C(204,218,206), P(0,0,0),P(w,0,0),P(w,0,wall),P(0,0,wall));
            Face(C(172,193,180), P(0,0,0),P(0,d,0),P(0,d,wall),P(0,0,wall));
            Face(C(235,218,191), P(0,0,0),P(w,0,0),P(w,d,0),P(0,d,0));
            pen.strokeColor=C(205,187,161);pen.lineWidth=.8f;
            for(float x=.5f;x<w;x+=.5f){pen.BeginPath();pen.MoveTo(P(x,0,0));pen.LineTo(P(x,d,0));pen.Stroke();}
        }
        void Model(string type,float x,float z,float a,float b,float h,float angle,string catalogId=null) {
            float rad=angle*Mathf.Deg2Rad;
            Vector2 V(float u,float v,float y)=>P(x+u*Mathf.Cos(rad)+v*Mathf.Sin(rad),z-u*Mathf.Sin(rad)+v*Mathf.Cos(rad),y);
            void Block(float u,float v,float width,float depth,float bottom,float top) {
                float l=u-width/2,r=u+width/2,n=v-depth/2,f=v+depth/2;
                var sides=new[]{new Vector2(l,n),new Vector2(r,n),new Vector2(r,f),new Vector2(l,f)};
                for(int i=0;i<4;i++){var p=sides[i];var q=sides[(i+1)%4];var A=V(p.x,p.y,top);var B=V(q.x,q.y,top);if(B.x<A.x) Face(i%2==0?C(159,108,75):C(184,135,94),A,B,V(q.x,q.y,bottom),V(p.x,p.y,bottom));}
                Face(type=="침대"?C(230,209,173):C(215,170,123),V(l,n,top),V(r,n,top),V(r,f,top),V(l,f,top));
            }
            var shape=new FurnitureData {type=type,w=a,d=b,h=h,catalogId=catalogId};
            foreach(var part in FurniturePart.Shape(shape)) {
                var c=part.center;var size=part.size;
                Block(c.x,c.z,size.x,size.z,c.y-size.y/2,c.y+size.y/2);
            }
        }
        if (placedItem != null) Model(item,w/2,d/2,w,d,wall,0,placedItem.catalogId);
        else if(single) Model(item,w/2,d/2,item=="의자"?.68f:1.25f,item=="침대"?1.05f:.68f,item=="침대"?.5f:.89f,0);
        else if(furnished && room.furniture!=null) foreach(var f in room.furniture) if(!f.removed) Model(f.type,f.x,f.z,f.w,f.d,f.h,f.yaw,f.catalogId);
    }
}
