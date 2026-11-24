using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

[Serializable] public class CatalogList { public CatalogItem[] products; }
[Serializable] public class CatalogItem {
    public string id, name, type, group, componentNote, source, image;
    public string visualMesh, visualMeshSha256, visualMeshVersion, geometryNote, sizeNote;
    public string option, meshUrl;
    public int visualHeightMm;
    public int widthMm, depthMm, heightMm, seatMm, seatWidthMm, seatDepthMm, topMm, legMm, drawerWidthMm, drawerDepthMm, drawerHeightMm;
    public bool HasVisualMesh => !string.IsNullOrEmpty(visualMesh);
    public int PlacementHeightMm => visualHeightMm > 0 ? visualHeightMm : heightMm;
    public FurnitureData Place() => new FurnitureData {
        catalogId=id, registeredMeshSha256=visualMesh == "registry" ? visualMeshSha256 : null,
        registeredWidthMm=visualMesh == "registry" ? widthMm : 0,
        registeredDepthMm=visualMesh == "registry" ? depthMm : 0,
        registeredHeightMm=visualMesh == "registry" ? PlacementHeightMm : 0,
        name=visualMesh == "registry" && !string.IsNullOrEmpty(option) ? name + " · " + option : name, type=type, w=widthMm*.001f, d=depthMm*.001f, h=PlacementHeightMm*.001f
    };
}

public partial class RoomPrototype {
    internal static CatalogItem[] Products => catalog ??= JsonUtility.FromJson<CatalogList>(
        Resources.Load<TextAsset>("FurnitureCatalog").text).products;
    static CatalogItem[] catalog;
    internal static CatalogItem Product(string id) => string.IsNullOrEmpty(id) ? null : Array.Find(Products, x=>x.id==id);
    internal static CatalogItem PlacedProduct(FurnitureData f)
    {
        if (string.IsNullOrEmpty(f.registeredMeshSha256)) return Product(f.catalogId);
        return new CatalogItem { id = f.catalogId, name = f.name, type = f.type,
            widthMm = f.registeredWidthMm, depthMm = f.registeredDepthMm, heightMm = f.registeredHeightMm,
            visualMesh = "registry", visualMeshSha256 = f.registeredMeshSha256 };
    }
    bool showCatalog = true;
    bool visualOnly = true;
    string catalogType = "의자";
    string productLink = "", linkResult = "", matchedLinkId;
    internal static CatalogItem ProductFromLink(string input) {
        var key = FurnitureProductLinks.Key(input);
        if (key == null) return null;
        CatalogItem found = null;
        foreach (var item in Products) {
            if (FurnitureProductLinks.Key(item.source) != key) continue;
            if (found != null && found.id != item.id) return null;
            found = item;
        }
        return found;
    }
    void PlaceCatalogProduct(CatalogItem product) {
        var furniture = product.Place();
        furniture.x = data.w * .5f; furniture.z = data.d * .5f;
        PlaceInPlanRoom(furniture);
        data.furniture.Add(furniture); selected = data.furniture.Count - 1; dirty = true; Go(4);
    }
    void ProductLinkUI() {
        AddRegistrySettings(body);
        Label(body, "상품 링크로 찾기", "section-title");
        if (!string.IsNullOrEmpty(RoomRegistrySettings.BaseUrl)) { RegistryLinkUI(); return; }
        var input = new TextField { value = productLink, name = "product-link-input" };
        input.AddToClassList("input"); body.Add(input);
        VisualElement resultBox = null;
        input.RegisterValueChangedCallback(e => {
            productLink = e.newValue; matchedLinkId = null; linkResult = ""; resultBox?.Clear();
        });
        input.RegisterCallback<FocusInEvent>(_ => input.schedule.Execute(() => {
            input.GetFirstAncestorOfType<ScrollView>()?.ScrollTo(input);
        }).ExecuteLater(250));
        Action(body, "링크로 가구 찾기", () => {
            matchedLinkId = null;
            var product = ProductFromLink(productLink);
            if (product != null && product.HasVisualMesh) {
                linkResult = ""; PlaceCatalogProduct(product); return;
            }
            if (product != null) {
                matchedLinkId = product.id;
                linkResult = product.name + " — 제원은 등록되어 있지만 3D 모델은 아직 준비되지 않았습니다.";
            } else {
                linkResult = string.IsNullOrWhiteSpace(productLink)
                    ? "상품 페이지 링크를 입력해 주세요."
                    : "등록된 상품을 찾지 못했습니다. 상품 링크를 확인해 주세요.";
            }
            Draw();
        }, "primary");
        Label(body, "등록된 상품의 3D 모델을 불러옵니다.", "meta");
        resultBox = Box(body, "link-result");
        if (!string.IsNullOrEmpty(linkResult)) Label(resultBox, linkResult, "note");
        var matched = Product(matchedLinkId);
        if (matched != null) Action(resultBox, "이 상품을 제원 기반 기본 형상으로 배치", () => PlaceCatalogProduct(matched), "secondary");
    }
    void CatalogUI() {
        ProductLinkUI();
        Label(body,"제품 데이터베이스","section-title");
        Text("3D 모델이 준비된 제품은 실제 생성한 경량 형상으로 배치합니다.");
        Action(body, visualOnly ? "전체 제품 보기 · 기본 형상 포함" : "3D 모델이 준비된 제품만 보기", () => { visualOnly = !visualOnly; Draw(); }, "nav");
        var categories = Box(body, "section-row");
        foreach (var kind in new[] { "의자", "책상", "침대", "옷장" }) {
            Action(categories, kind == catalogType ? "✓ " + kind : kind, () => { catalogType = kind; Draw(); }, "nav");
        }
        foreach(var product in Products) {
            if (product.type != catalogType || (visualOnly && !product.HasVisualMesh)) continue;
            var button=Action(body,"",()=>PlaceCatalogProduct(product),"project-row");
            Label(button,product.name,"row-title");
            Label(button, product.HasVisualMesh ? "AI 3D 모델 · 경량 형상" : "제원 기반 기본 형상 · 3D 모델 미등록", "meta");
            Label(button,$"{product.group} · {product.widthMm} × {product.depthMm} × {product.PlacementHeightMm} mm","meta");
            if(product.type=="침대" && !product.HasVisualMesh) Label(button,"프레임 단독 치수","meta");
            if(!string.IsNullOrEmpty(product.sizeNote)) Label(button,product.sizeNote,"meta");
            if(!string.IsNullOrEmpty(product.geometryNote)) Label(button,product.geometryNote,"meta");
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

