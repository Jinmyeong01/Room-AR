using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

[Serializable] public class CatalogList { public CatalogItem[] products; }
[Serializable] public class CatalogItem {
    public string id, name, type, group, componentNote, source, image;
    public string visualMesh, visualMeshSha256, visualMeshVersion, geometryNote, sizeNote;
    public string option, meshUrl, modelCredit;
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
    enum FurnitureSource { Catalog, Link, Basic }
    FurnitureSource furnitureSource = FurnitureSource.Catalog;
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
    void PlaceCatalogProduct(CatalogItem product) => AddPlacedFurniture(product.Place());
    void ProductLinkUI() {
        Label(body, "상품 페이지 주소", "field-label");
        if (UseSellerRegistry) { RegistryLinkUI(); return; }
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
        resultBox = Box(body, "link-result");
        if (!string.IsNullOrEmpty(linkResult)) Label(resultBox, linkResult, "note");
        var matched = Product(matchedLinkId);
        if (matched != null) Action(resultBox, "이 상품을 제원 기반 기본 형상으로 배치", () => PlaceCatalogProduct(matched), "secondary");
    }
    void CatalogUI() {
        var categories = Box(body, "catalog-categories");
        foreach (var kind in new[] { "의자", "책상", "침대", "옷장" }) {
            Action(categories, kind, () => { catalogType = kind; Draw(); },
                kind == catalogType ? "catalog-category active-category" : "catalog-category");
        }

        var filterRow = Box(body, "catalog-filter");
        Label(filterRow, "폭 × 깊이 × 높이", "catalog-unit");
        Action(filterRow, visualOnly ? "기본 형상도 보기" : "3D 모델만 보기",
            () => { visualOnly = !visualOnly; Draw(); }, "catalog-filter-action");

        foreach (var product in Products) {
            if (product.type != catalogType || (visualOnly && !product.HasVisualMesh)) continue;
            var button = Action(body, "", () => PlaceCatalogProduct(product), "project-row product-choice");
            Label(button, product.name, "row-title");
            string size = $"{product.widthMm} × {product.depthMm} × {product.PlacementHeightMm} mm";
            if (!product.HasVisualMesh)
                size += product.type == "침대" ? " · 기본 형상 · 프레임 기준" : " · 기본 형상";
            else if (product.PlacementHeightMm != product.heightMm)
                size += product.type == "침대" ? " · 매트리스 포함 높이 추정" : " · 표시 높이 추정";
            if (!string.IsNullOrEmpty(product.modelCredit))
                size += " · 공개 디자인 · 설계 치수";
            Label(button, size, "meta");
        }
        var credits = new Foldout { text = "공개 디자인의 출처와 이용 조건", value = false };
        body.Add(credits);
        credits.RegisterValueChangedCallback(change => {
            if (!change.newValue || credits.contentContainer.childCount > 0) return;
            foreach (var product in Products) {
                if (product.type != catalogType || string.IsNullOrEmpty(product.modelCredit)) continue;
                Label(credits, product.name, "field-label");
                Label(credits, product.modelCredit, "note");
            }
        });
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

