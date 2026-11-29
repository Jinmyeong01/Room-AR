using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;

[Serializable] public class PlanRect { public int x, z, w, d; }
[Serializable] public class PlanRegion {
    public string id, label; public int classId, areaPixels;
    public float anchorX, anchorZ; public PlanRect[] rectangles;
}
[Serializable] public class PlanCleanupSettings {
    public int opening_kernel_size, minimum_component_area_pixels, opening_normal_padding_pixels;
    public float contour_epsilon_pixels; public string opening_rule;
}
[Serializable] public class AnalyzedFloorplan {
    public string schema, imageSha256, model, checkpointSha256, sourceCommit, device, limitations, previewBase64;
    public int width, depth, cropX, cropY, processedWidth, processedHeight, sourceWidth, sourceHeight;
    public int geometryWidth, geometryHeight;
    public string pipelineVersion, maskRestoration;
    public PlanCleanupSettings cleanup;
    public float forwardSeconds, totalSeconds; public bool heightsInferred;
    public PlanRect[] wall, doors, windows; public PlanRegion[] rooms;
    [NonSerialized] internal byte[] floorCoverage;
}

public static class FloorplanGeometry
{
    public static void Validate(AnalyzedFloorplan p)
    {
        // Older saved projects used the inference grid and have no geometry grid fields.
        int gridWidth=p!=null && p.geometryWidth>0?p.geometryWidth:p?.processedWidth??0;
        int gridHeight=p!=null && p.geometryHeight>0?p.geometryHeight:p?.processedHeight??0;
        if (p == null || p.schema != "room-ar-floorplan/1" || p.width < 1 || p.depth < 1 ||
            gridWidth<1 || gridHeight<1 || gridWidth>8192 || gridHeight>8192 || (long)gridWidth*gridHeight>16000000 ||
            p.width > gridWidth || p.depth > gridHeight ||
            p.cropX < 0 || p.cropY < 0 || (long)p.cropX + p.width > gridWidth || (long)p.cropY + p.depth > gridHeight ||
            p.wall == null || p.wall.Length == 0 || p.rooms == null || p.rooms.Length == 0 || p.rooms.Length > 128)
            throw new InvalidDataException("도면 분석 데이터의 형식이나 범위가 올바르지 않습니다.");
        CheckRects(p.wall, p.width, p.depth);
        CheckRects(p.doors, p.width, p.depth); CheckRects(p.windows, p.width, p.depth);
        var ids = new HashSet<string>();
        foreach (var r in p.rooms) {
            if (r == null || string.IsNullOrEmpty(r.id) || !ids.Add(r.id) || r.rectangles == null || r.rectangles.Length == 0 ||
                !Finite(r.anchorX) || !Finite(r.anchorZ) || r.anchorX < 0 || r.anchorZ < 0 || r.anchorX > p.width || r.anchorZ > p.depth)
                throw new InvalidDataException("실내 공간 정보가 올바르지 않습니다.");
            CheckRects(r.rectangles, p.width, p.depth);
            if (!Contains(r.rectangles, r.anchorX, r.anchorZ)) throw new InvalidDataException("가구 시작 위치가 실내 영역 밖입니다.");
        }
    }
    static bool Finite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);
    static void CheckRects(PlanRect[] rects, int width, int depth)
    {
        if(width<1 || depth<1 || width>8192 || depth>8192 || (long)width*depth>16000000)
            throw new InvalidDataException("도면 격자가 허용된 이미지 크기를 벗어났습니다.");
        if (rects == null || rects.Length > 100000) throw new InvalidDataException("도면 영역 정보가 너무 많거나 없습니다.");
        foreach (var r in rects)
            if (r == null || r.x < 0 || r.z < 0 || r.w <= 0 || r.d <= 0 || (long)r.x+r.w > width || (long)r.z+r.d > depth)
                throw new InvalidDataException("도면 영역이 이미지 경계를 벗어났습니다.");
    }
    public static bool Contains(PlanRect[] rects, float x, float z)
    {
        foreach (var r in rects) if (x >= r.x && z >= r.z && x < r.x+r.w && z < r.z+r.d) return true;
        return false;
    }

    // The floor meshes use these exact rectangles. Combine adjacent room regions
    // before testing the footprint so a region seam has no physical effect.
    static byte[] CoveredFloor(AnalyzedFloorplan plan)
    {
        if (plan.floorCoverage != null) return plan.floorCoverage;
        var floor = new byte[checked(plan.width * plan.depth)];
        foreach (var region in plan.rooms)
            foreach (var rect in region.rectangles)
                for (int z = rect.z; z < rect.z + rect.d; z++)
                    Array.Fill(floor, (byte)1, z * plan.width + rect.x, rect.w);
        plan.floorCoverage = floor;
        return floor;
    }

    // A saved plan may have adjacent or overlapping region rectangles. Export the exact
    // union of usable pixels as non-overlapping strips so a patch of floor counts only once.
    internal static List<PlanRect> DisjointFloorRects(AnalyzedFloorplan plan, int limit)
    {
        if (plan.width < 1 || plan.depth < 1 || (long)plan.width * plan.depth > 16000000 ||
            plan.rooms == null || Array.Exists(plan.rooms, region => region?.rectangles == null)) return null;
        var floor = CoveredFloor(plan);
        var result = new List<PlanRect>();
        var previous = new Dictionary<(int, int), PlanRect>();
        var current = new Dictionary<(int, int), PlanRect>();
        for (int z = 0; z < plan.depth; z++) {
            int row = z * plan.width, end = row + plan.width;
            for (int cursor = row; cursor < end;) {
                int start = Array.IndexOf(floor, (byte)1, cursor, end - cursor);
                if (start < 0) break;
                int empty = Array.IndexOf(floor, (byte)0, start, end - start);
                cursor = empty < 0 ? end : empty;
                var key = (start - row, cursor - start);
                if (!previous.TryGetValue(key, out var rect)) {
                    if (result.Count >= limit) return null;
                    rect = new PlanRect { x = start - row, z = z, w = cursor - start };
                    result.Add(rect);
                }
                rect.d++;
                current.Add(key, rect);
            }
            (current, previous) = (previous, current);
            current.Clear();
        }
        return result;
    }

    public static bool ContainsFurniture(AnalyzedFloorplan plan, float metresPerPixel, FurnitureData item)
    {
        if (plan?.rooms == null || plan.width <= 0 || plan.depth <= 0 ||
            !Finite(metresPerPixel) || metresPerPixel <= 0 || item == null ||
            !Finite(item.x) || !Finite(item.z) || !Finite(item.w) || !Finite(item.d) || !Finite(item.yaw) ||
            item.w <= 0 || item.d <= 0) return false;

        var center = new Vector2(item.x, item.z) / metresPerPixel;
        float angle = (item.yaw % 360f) * Mathf.Deg2Rad;
        float cos = Mathf.Cos(angle), sin = Mathf.Sin(angle);
        var right = new Vector2(cos, -sin) * (.5f * item.w / metresPerPixel);
        var forward = new Vector2(sin, cos) * (.5f * item.d / metresPerPixel);
        Span<Vector2> corners = stackalloc Vector2[4] {
            center - right - forward, center + right - forward,
            center + right + forward, center - right + forward
        };
        // A corner exactly on a grid line can round either way. Limit this allowance
        // in both pixels and metres so a coarse legacy plan does not hide overhangs.
        float pixelTolerance = Mathf.Min(.001f, .00001f / metresPerPixel);
        var minimum = corners[0]; var maximum = corners[0];
        for (int i = 1; i < corners.Length; i++) {
            minimum = Vector2.Min(minimum, corners[i]);
            maximum = Vector2.Max(maximum, corners[i]);
        }
        if (minimum.x < -pixelTolerance || minimum.y < -pixelTolerance ||
            maximum.x > plan.width + pixelTolerance || maximum.y > plan.depth + pixelTolerance) return false;

        var floor = CoveredFloor(plan);
        int firstRow = Mathf.Clamp(Mathf.FloorToInt(minimum.y + pixelTolerance), 0, plan.depth - 1);
        int lastRow = Mathf.Clamp(Mathf.CeilToInt(maximum.y - pixelTolerance), firstRow + 1, plan.depth);
        for (int z = firstRow; z < lastRow; z++) {
            // The intersection of a convex footprint with a row is one interval
            // in X. Include every intersected cell, including enclosed floor holes.
            float left = float.PositiveInfinity, rightmost = float.NegativeInfinity;
            for (int i = 0; i < corners.Length; i++) {
                var a = corners[i]; var b = corners[(i + 1) % corners.Length];
                if (a.y > b.y) (a, b) = (b, a);
                if (a.y > z + 1 || b.y < z) continue;
                float x0 = a.x, x1 = b.x;
                if (b.y > a.y) {
                    float dx = b.x - a.x;
                    x0 += dx * Mathf.Clamp01((z - a.y) / (b.y - a.y));
                    x1 = a.x + dx * Mathf.Clamp01((z + 1 - a.y) / (b.y - a.y));
                }
                left = Mathf.Min(left, Mathf.Min(x0, x1));
                rightmost = Mathf.Max(rightmost, Mathf.Max(x0, x1));
            }
            int start = Mathf.Clamp(Mathf.FloorToInt(left + pixelTolerance), 0, plan.width - 1);
            int end = Mathf.Clamp(Mathf.CeilToInt(rightmost - pixelTolerance), start + 1, plan.width);
            if (Array.IndexOf(floor, (byte)0, z * plan.width + start, end - start) >= 0) return false;
        }
        return true;
    }

    // Unit-height extrusion in cropped pixel coordinates. Exposed faces only;
    // adjoining rectangles do not create internal walls. No Collider is added.
    public static Mesh Build(PlanRect[] rects, int width, int depth)
    {
        CheckRects(rects, width, depth);
        var filled = new bool[checked(width*depth)];
        var vertices = new List<Vector3>(); var triangles = new List<int>();
        bool At(int x,int z) => x >= 0 && z >= 0 && x < width && z < depth && filled[z*width+x];
        void Quad(Vector3 a,Vector3 b,Vector3 c,Vector3 d) {
            int n=vertices.Count; vertices.Add(a);vertices.Add(b);vertices.Add(c);vertices.Add(d);
            triangles.Add(n);triangles.Add(n+1);triangles.Add(n+2);triangles.Add(n);triangles.Add(n+2);triangles.Add(n+3);
        }
        foreach(var r in rects) {
            for(int z=r.z;z<r.z+r.d;z++) for(int x=r.x;x<r.x+r.w;x++) {
                int i=z*width+x; if(filled[i]) throw new InvalidDataException("도면의 같은 레이어에 중복 영역이 있습니다."); filled[i]=true;
            }
            float x0=r.x,z0=r.z,x1=r.x+r.w,z1=r.z+r.d;
            Quad(new(x0,0,z0),new(x1,0,z0),new(x1,0,z1),new(x0,0,z1));
            Quad(new(x0,1,z0),new(x0,1,z1),new(x1,1,z1),new(x1,1,z0));
        }
        for(int x=0;x<=width;x++) {
            int z=0;
            while(z<depth) {
                int sign=(At(x-1,z)?1:0)-(At(x,z)?1:0); if(sign==0){z++;continue;}
                int first=z++;
                while(z<depth && (At(x-1,z)?1:0)-(At(x,z)?1:0)==sign)z++;
                if(sign>0)Quad(new(x,0,first),new(x,1,first),new(x,1,z),new(x,0,z));
                else Quad(new(x,0,first),new(x,0,z),new(x,1,z),new(x,1,first));
            }
        }
        for(int z=0;z<=depth;z++) {
            int x=0;
            while(x<width) {
                int sign=(At(x,z-1)?1:0)-(At(x,z)?1:0); if(sign==0){x++;continue;}
                int first=x++;
                while(x<width && (At(x,z-1)?1:0)-(At(x,z)?1:0)==sign)x++;
                if(sign>0)Quad(new(first,0,z),new(x,0,z),new(x,1,z),new(first,1,z));
                else Quad(new(first,0,z),new(first,1,z),new(x,1,z),new(x,0,z));
            }
        }
        var mesh=new Mesh { name="AI floorplan geometry", indexFormat=IndexFormat.UInt32 };
        mesh.SetVertices(vertices);mesh.SetTriangles(triangles,0);mesh.RecalculateNormals();mesh.RecalculateBounds();return mesh;
    }
}
