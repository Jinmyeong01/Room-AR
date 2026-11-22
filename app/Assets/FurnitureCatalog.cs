using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

[Serializable] public class CatalogList { public CatalogItem[] products; }
[Serializable] public class CatalogItem {
    public string id, name, type, group, componentNote, source, image, provider;
    public string visualMesh, visualMeshSha256, visualMeshVersion, geometryNote, sizeNote;
    public int visualHeightMm;
    public int widthMm, depthMm, heightMm, seatMm, seatWidthMm, seatDepthMm, topMm, legMm, drawerWidthMm, drawerDepthMm, drawerHeightMm;
    public bool HasVisualMesh => !string.IsNullOrEmpty(visualMesh);
    public int PlacementHeightMm => visualHeightMm > 0 ? visualHeightMm : heightMm;
    public FurnitureData Place() => new FurnitureData {
        catalogId=id, name=name, type=type, w=widthMm*.001f, d=depthMm*.001f, h=PlacementHeightMm*.001f
    };
}

public partial class RoomPrototype {
    internal static CatalogItem[] Products => catalog ??= LoadProducts();
    static CatalogItem[] catalog;
    static CatalogItem[] LoadProducts()
    {
        var builtIn = Resources.Load<TextAsset>("FurnitureCatalog");
        var products = new List<CatalogItem>(JsonUtility.FromJson<CatalogList>(builtIn.text).products);
        var team = Resources.Load<TextAsset>("furniture_database");
        if (team == null) return products.ToArray();

        try {
            var database = JsonUtility.FromJson<TeamCatalog>(team.text);
            if (database == null || database.furniture_database == null ||
                (!string.IsNullOrEmpty(database.unit) && database.unit != "mm")) {
                Debug.LogWarning("Room AR: invalid team furniture catalog. Using the bundled catalog.");
                return products.ToArray();
            }
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var row in database.furniture_database) {
                if (row != null && !string.IsNullOrWhiteSpace(row.id) && seen.Add(row.id))
                    ApplyTeamProduct(products, row);
            }
        } catch (ArgumentException e) {
            Debug.LogWarning("Room AR: could not read the team furniture catalog. " + e.Message);
        }
        return products.ToArray();
    }

    static void ApplyTeamProduct(List<CatalogItem> products, TeamProduct row)
    {
        var type = row.category switch {
            "chair" => "의자", "desk" => "책상", "bed" => "침대", "wardrobe" or "storage" => "옷장", _ => null
        };
        var exterior = row.input?.exterior_dimensions_mm;
        var width = exterior?.width > 0 ? exterior.width : row.static_dimensions?.width_mm ?? 0;
        var depth = exterior?.depth > 0 ? exterior.depth : row.static_dimensions?.depth_mm ?? 0;
        var height = exterior?.height > 0 ? exterior.height : row.static_dimensions?.total_height_mm ?? 0;
        if (height <= 0) height = row.derived_dimensions?.nominal_total_height_mm ?? 0;
        if (type == null || string.IsNullOrWhiteSpace(row.name) || width <= 0 || depth <= 0 || height <= 0) return;

        var source = row.source?.product_url;
        if (string.IsNullOrWhiteSpace(source)) source = row.source_url;
        var index = products.FindIndex(item => item.id == row.id);
        var product = index < 0 ? null : products[index];
        if (product != null && !string.IsNullOrWhiteSpace(source) && product.source != source) {
            // Meshes and notes are tied to the exact product, even when the catalog ID is retained.
            var sourceKey = FurnitureProductLinks.Key(source);
            if (sourceKey == null || sourceKey != FurnitureProductLinks.Key(product.source)) product = null;
        }

        product ??= new CatalogItem { id = row.id, group = "팀 데이터" };
        product.name = row.name; product.type = type;
        product.widthMm = width; product.depthMm = depth; product.heightMm = height;
        if (!string.IsNullOrWhiteSpace(source)) product.source = source;
        if (!string.IsNullOrWhiteSpace(row.source?.provider)) product.provider = row.source.provider;
        var parts = row.components;
        if (parts != null) {
            if (parts.seat_height_mm > 0) product.seatMm = parts.seat_height_mm;
            if (parts.seat_width_mm > 0) product.seatWidthMm = parts.seat_width_mm;
            if (parts.seat_depth_mm > 0) product.seatDepthMm = parts.seat_depth_mm;
            if (parts.tabletop?.thickness_mm > 0) product.topMm = parts.tabletop.thickness_mm;
            if (parts.legs?.diameter_mm > 0) product.legMm = parts.legs.diameter_mm;
            var drawer = parts.drawer_unit;
            if (drawer != null && drawer.width_mm > 0 && drawer.height_mm > 0) {
                product.drawerWidthMm = drawer.width_mm;
                product.drawerDepthMm = drawer.depth_mm > 0 ? drawer.depth_mm : Mathf.RoundToInt(depth * .72f);
                product.drawerHeightMm = drawer.height_mm;
            }
        }
        if (index < 0) products.Add(product);
        else products[index] = product;
    }

    [Serializable] class TeamCatalog { public string unit; public TeamProduct[] furniture_database; }
    [Serializable] class TeamProduct {
        public string id, category, name, source_url;
        public TeamSource source;
        public TeamInput input;
        public TeamLegacyDimensions static_dimensions, derived_dimensions;
        public TeamParts components;
    }
    [Serializable] class TeamSource { public string provider, product_url; }
    [Serializable] class TeamInput { public TeamExterior exterior_dimensions_mm; }
    [Serializable] class TeamExterior { public int width, depth, height; }
    [Serializable] class TeamLegacyDimensions { public int width_mm, depth_mm, total_height_mm, nominal_total_height_mm; }
    [Serializable] class TeamParts {
        public TeamPart tabletop, legs, drawer_unit;
        public int seat_height_mm, seat_width_mm, seat_depth_mm;
    }
    [Serializable] class TeamPart { public int width_mm, depth_mm, height_mm, thickness_mm, diameter_mm; }

    internal static CatalogItem Product(string id) => string.IsNullOrEmpty(id) ? null : Array.Find(Products, x=>x.id==id);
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
        Label(body, "상품 링크로 찾기", "section-title");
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
            if(!string.IsNullOrEmpty(product.provider)) Label(button,product.provider,"meta");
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
