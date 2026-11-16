using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

[Serializable] public class CatalogList { public CatalogItem[] products; }
[Serializable] public class CatalogItem {
    public string id, name, type, group, componentNote, source, image;
    public int widthMm, depthMm, heightMm, seatMm, seatWidthMm, seatDepthMm, topMm, legMm, drawerWidthMm, drawerDepthMm, drawerHeightMm;
    public FurnitureData Place() => new FurnitureData {
        catalogId=id, name=name, type=type, w=widthMm*.001f, d=depthMm*.001f, h=heightMm*.001f
    };
}

public partial class RoomPrototype {
    internal static CatalogItem[] Products => catalog ??= JsonUtility.FromJson<CatalogList>(
        Resources.Load<TextAsset>("FurnitureCatalog").text).products;
    static CatalogItem[] catalog;
    internal static CatalogItem Product(string id) => string.IsNullOrEmpty(id) ? null : Array.Find(Products, x=>x.id==id);
    bool showCatalog = true;
    string catalogType = "의자";
    void CatalogUI() {
        Label(body,"제품 데이터베이스","section-title");
        Text("제품 제원을 적용한 기본 형상으로 배치합니다.");
        var categories = Box(body, "section-row");
        foreach (var kind in new[] { "의자", "책상", "침대", "옷장" }) {
            Action(categories, kind == catalogType ? "✓ " + kind : kind, () => { catalogType = kind; Draw(); }, "nav");
        }
        foreach(var product in Products) {
            if (product.type != catalogType) continue;
            var button=Action(body,"",()=>{
                data.furniture.Add(product.Place()); selected=data.furniture.Count-1; dirty=true; Go(4);
            },"project-row");
            Label(button,product.name,"row-title");
            Label(button,$"{product.group} · {product.widthMm} × {product.depthMm} × {product.heightMm} mm","meta");
            if(product.type=="침대") Label(button,"프레임 단독 치수","meta");
            if(!string.IsNullOrEmpty(product.componentNote)) Label(button,product.componentNote,"meta");
        }
    }
}

public struct FurniturePart {
    public Vector3 center,size;
    public bool round;
    public FurniturePart(float x,float z,float y,float w,float d,float h,bool cylinder=false) {
        center=new Vector3(x,y,z); size=new Vector3(w,h,d); round=cylinder;
    }
    public static IEnumerable<FurniturePart> Shape(FurnitureData f) {
        var p=RoomPrototype.Product(f.catalogId);
        float w=f.w,d=f.d,h=f.h;
        if(f.type=="침대" || f.type=="옷장") { yield return new FurniturePart(0,0,h/2,w,d,h); yield break; }
        bool chair=f.type=="의자";
        float seat=chair ? h*.52f : h;
        if(p!=null && p.seatMm>0) seat=h*p.seatMm/p.heightMm;
        float thick=p!=null && p.topMm>0 ? h*p.topMm/p.heightMm : Mathf.Min(.08f,seat);
        float sw=p!=null && p.seatWidthMm>0 ? w*p.seatWidthMm/p.widthMm : w;
        float sd=p!=null && p.seatDepthMm>0 ? d*p.seatDepthMm/p.depthMm : d;
        float leg=p!=null && p.legMm>0 ? w*p.legMm/p.widthMm : .06f;
        float lh=Mathf.Max(.01f,seat-thick);
        foreach(int i in new[]{-1,1}) foreach(int j in new[]{-1,1})
            yield return new FurniturePart(i*(w/2-.04f),j*(d/2-.04f),lh/2,leg,leg,lh,p!=null && p.legMm>0);
        yield return new FurniturePart(0,0,seat-thick/2,sw,sd,thick);
        if(chair) yield return new FurniturePart(0,d/2-.03f,(seat+h)/2,w,.06f,h-seat);
        if(p!=null && p.drawerWidthMm>0){
            float dw=w*p.drawerWidthMm/p.widthMm, dd=d*p.drawerDepthMm/p.depthMm, dh=h*p.drawerHeightMm/p.heightMm;
            yield return new FurniturePart(w/2-dw/2,0,dh/2,dw,dd,dh);
        }
    }
}

