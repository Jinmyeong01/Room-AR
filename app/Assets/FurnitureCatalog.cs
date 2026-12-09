using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

[Serializable] public class CatalogList { public CatalogItem[] products; }
[Serializable] public class CatalogItem {
    public string id, name, type, group, componentNote, source, image;
    public string visualMesh, visualMeshSha256, visualMeshVersion, geometryNote, sizeNote;
    public string option, meshUrl, modelCredit, modelColor;
    public bool TryGetModelColor(out Color swatch)
    {
        swatch = default;
        return modelColor?.Length == 7 && modelColor[0] == '#' && ColorUtility.TryParseHtmlString(modelColor, out swatch);
    }
    public int visualHeightMm;
    public int widthMm, depthMm, heightMm, seatMm, seatWidthMm, seatDepthMm, topMm, legMm, drawerWidthMm, drawerDepthMm, drawerHeightMm;
    public bool HasVisualMesh => !string.IsNullOrEmpty(visualMesh);
    public int PlacementHeightMm => visualHeightMm > 0 ? visualHeightMm : heightMm;
    public FurnitureData Place() => new FurnitureData {
        catalogId=id, modelColor=modelColor, registeredMeshSha256=visualMesh == "registry" ? visualMeshSha256 : null,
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
    static RoomData CreateSampleRoom()
    {
        var desk = Product("DESK-001");
        var chair = Product("CHAIR-003");
        if (desk?.HasVisualMesh != true || chair?.HasVisualMesh != true) return null;

        var room = new RoomData { name = "샘플 방 · 의자 두 개와 책상", w = 4f, d = 3f };
        float centerX = room.w / 2f, centerZ = room.d / 2f;
        void Add(CatalogItem product, float z, float yaw)
        {
            var item = product.Place();
            item.x = centerX;
            item.z = z;
            item.yaw = yaw;
            room.furniture.Add(item);
        }
        Add(desk, centerZ, 0f);
        // BERGMUND's backrest is on its local +Z edge. Face each seat toward the desk.
        Add(chair, centerZ - 1f, 180f);
        Add(chair, centerZ + 1f, 0f);
        return room;
    }
    internal static CatalogItem PlacedProduct(FurnitureData f)
    {
        if (string.IsNullOrEmpty(f.registeredMeshSha256)) return Product(f.catalogId);
        return new CatalogItem { id = f.catalogId, name = f.name, type = f.type, modelColor = f.modelColor,
            widthMm = f.registeredWidthMm, depthMm = f.registeredDepthMm, heightMm = f.registeredHeightMm,
            visualMesh = "registry", visualMeshSha256 = f.registeredMeshSha256 };
    }
    enum FurnitureSource { Catalog, Link, Basic, Photo }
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
        input.AddToClassList("input"); ConfigureLinkInput(input); body.Add(input);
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
    readonly CatalogPreviewAtlas catalogPreviews = new CatalogPreviewAtlas();
    string catalogQuery = "";
    static Func<bool> TrackCardTaps(VisualElement grid)
    {
        var scroll = grid.GetFirstAncestorOfType<ScrollView>();
        int cardPointer = -1, swipeReleasedFrame = -1;
        Vector2 pressPosition = default;
        float pressScroll = 0;
        bool swiped = false;
        // A button can receive its release inside its bounds even after a swipe on a tall card.
        grid.RegisterCallback<PointerDownEvent>(e => {
            if (e.button != 0 || !e.isPrimary) return;
            cardPointer = e.pointerId; pressPosition = e.position; pressScroll = scroll.scrollOffset.y;
            swiped = false; swipeReleasedFrame = -1;
        }, TrickleDown.TrickleDown);
        grid.RegisterCallback<PointerMoveEvent>(e => {
            if (e.pointerId == cardPointer && ((Vector2)e.position - pressPosition).sqrMagnitude >= 64f) swiped = true;
        }, TrickleDown.TrickleDown);
        grid.RegisterCallback<PointerUpEvent>(e => {
            if (e.pointerId != cardPointer) return;
            cardPointer = -1;
            if (swiped || ((Vector2)e.position - pressPosition).sqrMagnitude >= 64f ||
                Mathf.Abs(scroll.scrollOffset.y - pressScroll) > 2f) swipeReleasedFrame = Time.frameCount;
        }, TrickleDown.TrickleDown);
        grid.RegisterCallback<NavigationSubmitEvent>(_ => swipeReleasedFrame = -1, TrickleDown.TrickleDown);
        return () => swipeReleasedFrame != Time.frameCount;
    }
    void SetCatalogPicture(VisualElement picture, Sprite sprite, bool hasMesh)
    {
        picture.Clear();
        if (sprite == null) {
            Label(picture, hasMesh ? "3D 모델" : "제원 기반 형상", "product-placeholder");
            return;
        }
        var image = new Image { sprite = sprite, scaleMode = ScaleMode.ScaleToFit, pickingMode = PickingMode.Ignore };
        image.AddToClassList("product-render");
        picture.Add(image);
    }

    void CatalogUI(VisualElement controls) {
        var categories = Box(controls, "catalog-categories");
        foreach (var kind in new[] { "의자", "책상", "침대", "옷장" }) {
            Action(categories, kind, () => { catalogType = kind; catalogQuery = ""; Draw(); },
                kind == catalogType ? "catalog-category active-category" : "catalog-category");
        }
        var search = new TextField { name = "catalog-search", value = catalogQuery };
        search.AddToClassList("catalog-search");
        search.textEdition.placeholder = catalogType + " 이름 검색";
        controls.Add(search);
        var filterRow = Box(controls, "catalog-filter");
        var count = Label(filterRow, "", "catalog-unit");
        Action(filterRow, visualOnly ? "기본 형상도 보기" : "3D 모델만 보기",
            () => { visualOnly = !visualOnly; Draw(); }, "catalog-filter-action");

        var grid = Box(body, "product-grid");
        var cardTapped = TrackCardTaps(grid);
        var empty = Label(body, "검색 결과가 없어요. 다른 이름을 입력해 보세요.", "meta");
        void Filter() {
            int visible = 0;
            foreach (var tile in grid.Children()) {
                var item = (CatalogItem)tile.userData;
                bool match = item.name.IndexOf(catalogQuery.Trim(), StringComparison.OrdinalIgnoreCase) >= 0;
                tile.style.display = match ? DisplayStyle.Flex : DisplayStyle.None;
                if (match) visible++;
            }
            count.text = visible + "개  ·  폭 × 깊이 × 높이 (cm)";
            empty.style.display = visible == 0 ? DisplayStyle.Flex : DisplayStyle.None;
        }
        VisualElement AddCard(CatalogItem product, Action choose) {
            var tile = Box(grid, "product-tile");
            tile.userData = product;
            var button = Action(tile, "", () => { if (cardTapped()) choose(); }, "product-choice");
            button.name = "choose-" + product.id;
            button.tooltip = product.name;
            var picture = Box(button, "product-picture");
            picture.name = "picture";
            if (product.visualMesh == "registry") {
                Label(picture, "판매자 등록 모델", "product-placeholder");
            } else {
                SetCatalogPicture(picture, catalogPreviews.Find(product), product.HasVisualMesh);
            }
            Label(button, product.name, "row-title");
            string size = $"{product.widthMm / 10f:0.#} × {product.depthMm / 10f:0.#} × {product.PlacementHeightMm / 10f:0.#}";
            Label(button, size, "meta");
            if (product.visualMesh == "registry")
                Label(button, string.IsNullOrEmpty(product.option) ? "판매자 등록" : product.option + " · 판매자 등록", "product-note");
            else if (product.PlacementHeightMm != product.heightMm)
                Label(button, "표시 높이 추정", "product-note");
            else if (!string.IsNullOrEmpty(product.modelCredit))
                Label(button, "공개 디자인 · 설계 치수", "product-note");
            return tile;
        }
        foreach (var product in Products) {
            if (product.type == catalogType && (!visualOnly || product.HasVisualMesh))
                AddCard(product, () => AddPlacedFurniture(product.Place(), true));
        }
        if (UseSellerRegistry) BindPublishedCatalog(grid, controls, catalogType, AddCard, Filter);
        Filter();
        search.RegisterValueChangedCallback(change => {
            catalogQuery = change.newValue ?? "";
            Filter();
        });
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

