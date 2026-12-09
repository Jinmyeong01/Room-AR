using System.Collections;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UIElements;

public static partial class LightweightMeshPlayCheck
{
    static IEnumerator CheckCatalogGallery()
    {
        var options = Root.Q("view-options-menu");
        var orbit = options?.Q<Button>("room-orbit-toggle");
        Require(orbit != null && options.resolvedStyle.display == DisplayStyle.None &&
            Root.Query<Button>("room-orbit-toggle").ToList().Count == 1,
            "Room orbit starts inside the closed view options menu");
        Press(Root.Q<Button>("view-options")); yield return Wait();
        Require(options.resolvedStyle.display == DisplayStyle.Flex && Root.worldBound.Contains(orbit.worldBound.center),
            "Opening view options reveals a reachable orbit control in portrait");
        bool previousMode = Get<bool>("orbitMode");
        Press(orbit); yield return Wait();
        Require(Get<bool>("orbitMode") != previousMode, "The orbit option selects the camera drag mode");
        yield return Shot("room-view-options");
        Press(orbit);
        Press(Root.Q<Button>("view-options")); yield return Wait();
        Require(options.resolvedStyle.display == DisplayStyle.None && Get<bool>("orbitMode") == previousMode,
            "Closing view options restores the compact placement controls");
        CheckRegisteredFurniturePreviews();
        Press("추가"); yield return Wait();
        var chair = Product("CHAIR-003");
        foreach (var kind in new[] { "의자", "책상", "침대", "옷장" }) {
            Press(kind); yield return Wait();
            var cards = Root.Query<Button>(className: "product-choice").ToList();
            var products = Products.Where(p => p.type == kind && p.HasVisualMesh).ToArray();
            Require(cards.Count == products.Length && cards.Count == 15, kind + ": all fifteen options visible in the list");
            foreach (var p in products) {
                var tile = Root.Q<Button>("choose-" + p.id);
                var sprite = tile?.Q<Image>(className: "product-render")?.sprite;
                Require(sprite != null && sprite.name == p.id && tile.Q<Label>(className: "row-title").text == p.name,
                    "Catalog preview matches product geometry, size and label: " + p.id);
            }
            var scroll = Root.Q<ScrollView>("catalog-scroll");
            scroll.ScrollTo(cards.Last()); yield return Wait();
            Require(scroll.scrollOffset.y > 40 && cards.Last().worldBound.Overlaps(scroll.contentViewport.worldBound),
                "Vertical scrolling reaches last " + kind + " card");
        }
        Press("의자"); yield return Wait();
        var firstCards = Root.Query<Button>(className: "product-choice").ToList();
        var portraitRoom = Root.Q("catalog-room-preview");
        var portraitList = Root.Q<ScrollView>("catalog-scroll");
        var controls = Root.Q(className: "catalog-controls");
        portraitList.scrollOffset = Vector2.zero; yield return Wait();
        Require(portraitRoom != null && portraitRoom.Q<Image>()?.image is RenderTexture &&
            portraitRoom.worldBound.height > 90 && portraitRoom.worldBound.Overlaps(portraitList.contentViewport.worldBound) &&
            portraitRoom.GetFirstAncestorOfType<ScrollView>() == portraitList &&
            controls?.GetFirstAncestorOfType<ScrollView>() == portraitList &&
            firstCards.All(c => c.GetFirstAncestorOfType<ScrollView>() == portraitList) &&
            controls.worldBound.yMin >= portraitRoom.worldBound.yMax - 1 &&
            firstCards[0].worldBound.yMin >= controls.worldBound.yMax - 1,
            "The interactive room, controls and cards share one portrait scroll view in reading order");
        Require(Mathf.Abs(firstCards[0].worldBound.y - firstCards[1].worldBound.y) < 2 &&
                firstCards[2].worldBound.y > firstCards[0].worldBound.yMax - 1, "Portrait catalog has two columns");
        yield return Shot("catalog-gallery-phone");
        var search = Root.Q<TextField>("catalog-search");
        search.value = "bergmund"; yield return Wait();
        Require(Root.Query<Button>(className: "product-choice").ToList().Count(b => b.parent.resolvedStyle.display != DisplayStyle.None) == 1,
            "Case-insensitive search isolates the requested chair");
        search.value = "ZZZ-empty"; yield return Wait();
        Require(Root.Query<Button>(className: "product-choice").ToList().All(b => b.parent.resolvedStyle.display == DisplayStyle.None),
            "No stale cards after search with no matches");
        search.value = ""; yield return Wait();
        yield return CheckPortraitGalleryScroll(portraitList, portraitRoom, controls, firstCards);
        var removedId = Data.furniture[1].id;
        yield return CheckCatalogRoomGestures();
        int prior = Data.furniture.Count;
        Press(Row(chair.name)); yield return Wait();
        CheckGalleryAddition(chair, prior + 1);
        Require(ReferenceEquals(portraitList, Root.Q<ScrollView>("catalog-scroll")),
            "Portrait placement preserves the live catalog list");
        try {
            ConfigureGameView("Room AR catalog desktop", 1440, 900);
            yield return Wait(1);
            var room = Root.Q("catalog-room-preview");
            var scroll = Root.Q<ScrollView>("catalog-scroll");
            var cards = Root.Query<Button>(className: "product-choice").ToList();
            Require(room != null && room.GetFirstAncestorOfType<ScrollView>() != scroll &&
                Root.Q(className: "catalog-controls").GetFirstAncestorOfType<ScrollView>() == scroll &&
                room.worldBound.xMin >= scroll.worldBound.xMax - 1 && room.worldBound.width > 200 &&
                room.Q<Image>().image is RenderTexture, "Desktop shows the current room beside the scrolling list");
            Require(Mathf.Abs(cards[2].worldBound.y - cards[0].worldBound.y) < 2 && cards[3].worldBound.y > cards[0].worldBound.y,
                "Desktop catalog has three columns");
            yield return Shot("catalog-gallery-wide");
            var last = Products.Last(p => p.type == "의자" && p.HasVisualMesh);
            // Fill several rows of the placed list using real models that fit the measured sample room.
            foreach (var extra in Products.Where(p => p.type == "의자" && p.HasVisualMesh && p.id != chair.id && p.id != last.id)
                .OrderBy(p => (long)p.widthMm * p.depthMm).Take(3)) {
                int before = Data.furniture.Count;
                Press(Root.Q<Button>("choose-" + extra.id)); yield return Wait();
                CheckGalleryAddition(extra, before + 1);
            }
            var lastCard = Root.Q<Button>("choose-" + last.id);
            scroll.ScrollTo(lastCard); yield return Wait();
            var offset = scroll.scrollOffset.y;
            prior = Data.furniture.Count;
            Press(lastCard); yield return Wait();
            CheckGalleryAddition(last, prior + 1);
            Require(ReferenceEquals(scroll, Root.Q<ScrollView>("catalog-scroll")) && offset > 10 && scroll.scrollOffset.y > 10,
                "Desktop placement keeps the gallery open at the scrolled position");
            Press("배치 편집으로"); yield return Wait();
            CheckPlaced(last, prior + 1, "Desktop gallery");
            ConfigurePortraitView(); yield return Wait(1);
            yield return CheckPlacedCardsAndDelete();
            var ids = Data.furniture.Select(f => f.id).ToArray();
            var projectId = Data.projectId;
            Press("기기에 저장"); yield return Wait();
            Press("목록"); yield return Wait();
            Press(Root.Q<Button>("saved-room-" + projectId)); yield return Wait();
            Require(Get<int>("screen") == 4 && !ids.Contains(removedId) &&
                Data.furniture.Select(f => f.id).SequenceEqual(ids) && Get<List<GameObject>>("models").Count == ids.Length,
                "Reopening the saved layout preserves the surviving instances and excludes the deleted chair");
#if UNITY_EDITOR_OSX
            // This runs the same mesh/instance packer used by the whole-layout QR.
            CheckPhoneLayoutGeometry();
#endif
        } finally { ConfigurePortraitView(); }
    }

    static IEnumerator CheckPortraitGalleryScroll(ScrollView scroll, VisualElement room, VisualElement controls, List<Button> cards)
    {
        var viewport = scroll.contentViewport;
        int VisibleCards() => cards.Count(c => viewport.worldBound.Contains(c.worldBound.center));
        int atTop = VisibleCards();
        var last = cards.Last();
        // Scroll over the catalog with real wheel events. A wheel over the 3D room controls its camera.
        for (int i = 0; i < 16 && !viewport.worldBound.Contains(last.worldBound.center); i++) {
            using (var wheel = WheelEvent.GetPooled(new Event { type = EventType.ScrollWheel,
                mousePosition = viewport.worldBound.center, delta = new Vector2(0, 8) }))
                SendPointerEvent(viewport, wheel);
            yield return Wait(.08f);
        }
        int visible = VisibleCards();
        Require(scroll.scrollOffset.y > 40 && room.worldBound.yMax <= viewport.worldBound.yMin + 1 &&
            controls.worldBound.yMax <= viewport.worldBound.yMin + 1 && viewport.worldBound.Contains(last.worldBound.center) &&
            visible >= 4 && visible > atTop,
            $"Scrolling moves both the room and controls out of view and exposes more cards ({atTop} to {visible})");
        yield return Shot("catalog-gallery-phone-scrolled");
        var originalIds = Data.furniture.Select(f => f.id).ToArray();
        float beforeSwipe = scroll.scrollOffset.y;
        yield return SwipeCard(last, 48);
        Require(beforeSwipe - scroll.scrollOffset.y > 2 && Data.furniture.Select(f => f.id).SequenceEqual(originalIds),
            "A vertical touch swipe on a catalog card scrolls the list without placing the product");
        scroll.ScrollTo(last); yield return Wait();
        float offset = scroll.scrollOffset.y;
        // Submit the fully visible card in place. Press() would first scroll it into view.
        using (var submit = NavigationSubmitEvent.GetPooled()) { submit.target = last; last.SendEvent(submit); }
        yield return Wait();
        CheckGalleryAddition((CatalogItem)last.parent.userData, originalIds.Length + 1);
        Require(ReferenceEquals(scroll, Root.Q<ScrollView>("catalog-scroll")) &&
            Mathf.Abs(offset - scroll.scrollOffset.y) < 2 && viewport.worldBound.Contains(last.worldBound.center),
            "Choosing a visible product keeps the same portrait scroll offset");
        scroll.scrollOffset = Vector2.zero; yield return Wait();
        Require(viewport.worldBound.Contains(room.worldBound.center), "Scrolling back reveals the live room again");
        Press(Root.Q<Button>("catalog-delete")); yield return Wait();
        Require(Data.furniture.Select(f => f.id).SequenceEqual(originalIds),
            "Deleting the newly chosen product preserves the original sample layout");
        scroll.scrollOffset = Vector2.zero; yield return Wait();
    }

    static IEnumerator SwipeCard(Button card, float distance)
    {
        Vector2 point = card.worldBound.center;
        var scroll = card.GetFirstAncestorOfType<ScrollView>();
        var clip = scroll.contentViewport.worldBound;
        point.y = Mathf.Clamp(point.y, clip.yMin + 5, clip.yMax - 5);
        Require(card.worldBound.Contains(point), "The simulated finger starts on the visible card");
        for (int i = 0; i <= 4; i++) {
            var phase = i == 0 ? TouchPhase.Began : i == 4 ? TouchPhase.Ended : TouchPhase.Moved;
            Vector2 step = new Vector2(0, distance / 3);
            Vector2 position = point + step * Mathf.Min(i, 3);
            var touch = new Touch { fingerId = 0, type = TouchType.Direct, position = position,
                rawPosition = position, deltaPosition = phase == TouchPhase.Moved ? step : Vector2.zero,
                deltaTime = .04f, tapCount = 1, phase = phase };
            using (EventBase e = phase == TouchPhase.Began ? PointerDownEvent.GetPooled(touch, EventModifiers.None)
                : phase == TouchPhase.Ended ? PointerUpEvent.GetPooled(touch, EventModifiers.None)
                : PointerMoveEvent.GetPooled(touch, EventModifiers.None)) {
                if (i == 0) Require(((IPointerEvent)e).pointerType == UnityEngine.UIElements.PointerType.touch,
                    "The runtime panel receives a touch contact on the furniture card");
                SendPointerEvent(card, e);
            }
            yield return Wait(.04f);
        }
        float lastOffset = scroll.scrollOffset.y;
        int stable = 0;
        for (int i = 0; i < 45 && stable < 3; i++) {
            yield return Wait(.08f);
            float current = scroll.scrollOffset.y;
            stable = Mathf.Abs(lastOffset - current) < .2f ? stable + 1 : 0;
            lastOffset = current;
        }
    }

    static IEnumerator CheckPlacedCardsAndDelete()
    {
        var cards = Root.Query<Button>(className: "placed-choice").ToList();
        Require(Get<int>("screen") == 4 && Root.Q<Foldout>("furniture-details") == null && Root.Q<FloatField>() == null &&
            Root.Query<Button>().ToList().All(b => b.text != "수치 조정") &&
            Root.Q<Button>("delete-" + Data.furniture[Get<int>("selected")].id)?.text == "삭제",
            "The placement editor offers the selected furniture delete action inside the selected furniture picture");
        Require(cards.Count == Data.furniture.Count && Data.furniture.All(item =>
            PlacedFurnitureCard(item).Query<Image>().ToList().Any(image => image.sprite != null && image.sprite.name == item.catalogId)),
            "Each placed item has a separate card with its own catalog model thumbnail");
        var scroll = Root.Q<ScrollView>("placement-scroll");
        var room = Root.Q("placement-preview");
        var delete = Root.Q<Button>("delete-" + Data.furniture[Get<int>("selected")].id);
        Require(scroll != null && room.GetFirstAncestorOfType<ScrollView>() == scroll &&
            Button("평면").GetFirstAncestorOfType<ScrollView>() == scroll &&
            cards.All(c => c.GetFirstAncestorOfType<ScrollView>() == scroll) &&
            delete.GetFirstAncestorOfType<ScrollView>() == scroll,
            "The placement preview, tools and placed cards scroll together with the selected picture delete action");
        scroll.scrollOffset = Vector2.zero; yield return Wait();
        float footerY = Root.Q(className: "placement-footer").worldBound.center.y;
        yield return Shot("catalog-editor-placed-cards-phone");
        scroll.ScrollTo(cards.Last()); yield return Wait();
        var clip = scroll.contentViewport.worldBound;
        Require(scroll.scrollOffset.y > 40 && room.worldBound.yMax <= clip.yMin + 1 &&
            Mathf.Abs(Root.Q(className: "placement-footer").worldBound.center.y - footerY) <= 1 && cards.Count(c => clip.Contains(c.worldBound.center)) >= 4,
            "Scrolling the placement editor shows the card grid and keeps its bottom action fixed");
        yield return Shot("catalog-editor-placed-cards-phone-scrolled");
        var twins = Data.furniture.Where(f => f.catalogId == "CHAIR-003").ToArray();
        Require(twins.Length == 2 && twins[0].id != twins[1].id, "Identical chairs have distinct placement card IDs");
        var titles = twins.Select(item => PlacedFurnitureCard(item).Q<Label>(className: "row-title").text).ToArray();
        Require(titles[0] != titles[1] && titles.All(t => t.Contains(twins[0].name)),
            "The two copies are visibly distinguished by their placement card titles");
        foreach (var item in twins) {
            Press(PlacedFurnitureCard(item)); yield return Wait();
            var highlighted = Root.Query<Button>(className: "placed-selected").ToList();
            Require(Get<int>("screen") == 4 && Data.furniture[Get<int>("selected")] == item && highlighted.Count == 1 &&
                highlighted[0] == PlacedFurnitureCard(item) &&
                highlighted[0].resolvedStyle.borderTopColor.g > highlighted[0].resolvedStyle.borderTopColor.r &&
                highlighted[0].resolvedStyle.backgroundColor == PlacedFurnitureCard(twins.First(f => f != item)).resolvedStyle.backgroundColor,
                "The placement card selects its exact chair instance " + item.id);
        }
        var untouchedId = Data.furniture[Get<int>("selected")].id;
        var unselected = cards.Last(c => ((FurnitureData)c.userData).id != untouchedId);
        scroll.ScrollTo(unselected); yield return Wait();
        float beforeSwipe = scroll.scrollOffset.y;
        yield return SwipeCard(unselected, 48);
        Require(beforeSwipe - scroll.scrollOffset.y > 2 && Data.furniture[Get<int>("selected")].id == untouchedId,
            "A touch swipe on an unselected placed card scrolls without changing which chair is selected");
        var target = twins[1];
        var siblingIds = Data.furniture.Where(f => f != target).Select(f => f.id).ToArray();
        string targetState = JsonUtility.ToJson(target);
        int index = Data.furniture.IndexOf(target);
        Press(Root.Q<Button>("delete-" + target.id)); yield return Wait();
        Require(Get<int>("screen") == 4 && Data.furniture.Select(f => f.id).SequenceEqual(siblingIds) &&
            Root.Q<Button>("placed-" + target.id) == null && PlacedFurnitureCard(twins[0]) != null &&
            Get<List<GameObject>>("models").Count == siblingIds.Length,
            "Deleting the selected chair removes its mesh and thumbnail while its identical sibling remains");
        Press(Root.Q<Button>("editor-undo")); yield return Wait();
        Require(Data.furniture[index] == target && Data.furniture[Get<int>("selected")] == target &&
            JsonUtility.ToJson(target) == targetState && PlacedFurnitureCard(target) != null && Invoke<Transform>("ModelFor", target) != null,
            "Undo restores the same chair, card, pose and place in the list");
    }

    static void CheckGalleryAddition(CatalogItem product, int count)
    {
        var placed = Data.furniture.Last();
        var model = Invoke<Transform>("ModelFor", placed);
        var filter = model?.GetComponentInChildren<MeshFilter>();
        Require(Get<int>("screen") == 3 && Data.furniture.Count == count && placed.catalogId == product.id &&
            filter != null && filter.sharedMesh.name == product.id + " visual" && Root.Q("catalog-room-preview") != null,
            "Selecting " + product.id + " adds that exact mesh in the current catalog");
        Require(Vector3.Distance(Vector3.Scale(filter.sharedMesh.bounds.size, filter.transform.lossyScale),
                new Vector3(placed.w, placed.h, placed.d)) < .0001f,
            "The gallery preview retains the catalog item's physical dimensions");
    }

    static IEnumerator CheckCatalogRoomGestures()
    {
        // This normal entry point starts with two chairs of the same product around a desk.
        var target = Data.furniture[1];
        var original = new Vector2(target.x, target.z);
        var destination = original + new Vector2(-.65f, 0);
        var siblings = Data.furniture.Where(f => f != target).ToArray();
        var initialSiblings = siblings.Select(f => JsonUtility.ToJson(f)).ToArray();
        var room = Root.Q("catalog-room-preview");
        Vector2 start = MeshPoint(Data.furniture.IndexOf(target));
        Vector2 end = start + FloorPanelPoint(destination) - FloorPanelPoint(original);
        Require(room.worldBound.Contains(end), "Gallery drag target is inside the actual portrait viewport");
        Pointer(EventType.MouseDown, start, target: room);
        Pointer(EventType.MouseDrag, end, target: room);
        Pointer(EventType.MouseUp, end, target: room); yield return Wait();
        Require(Data.furniture[Get<int>("selected")] == target &&
            Vector2.Distance(new Vector2(target.x, target.z), destination) < .015f &&
            !room.HasPointerCapture(PointerId.mousePointerId) && Root.Q<Label>("catalog-selection").text.Contains(target.name),
            "Dragging a chair in the portrait preview selects and moves the touched instance");
        Require(siblings.Select(f => JsonUtility.ToJson(f)).SequenceEqual(initialSiblings),
            "The desk and the other instance of the same chair keep their exact poses");

        var beforeRotate = target.yaw;
        Press(Root.Q<Button>("catalog-rotate-right")); yield return Wait();
        Require(Mathf.Abs(Mathf.DeltaAngle(beforeRotate, target.yaw)) > 1 &&
            siblings.Select(f => JsonUtility.ToJson(f)).SequenceEqual(initialSiblings),
            "The catalog rotation control turns only the selected instance");
        Press(Root.Q<Button>("catalog-rotate-left")); yield return Wait();
        Require(Mathf.Abs(Mathf.DeltaAngle(beforeRotate, target.yaw)) < .01f, "Opposite catalog rotation restores the original yaw");

        var beforeOrbit = JsonUtility.ToJson(Data);
        foreach (bool horizontal in new[] { true, false }) {
            var rect = room.worldBound;
            var blank = new Vector2(rect.xMin + rect.width*.1f, rect.yMin + rect.height*.15f);
            Require(Invoke<int>("PickFurniture", blank) == -1, "Empty catalog background is clear before orbit gesture");
            var delta = horizontal ? new Vector2(rect.width*.16f, 0) : new Vector2(0, rect.height*.14f);
            var oldOrbit = Get<Vector2>("previewOrbit");
            var camera = Get<Camera>("cam");
            var oldRotation = camera.transform.rotation;
            Pointer(EventType.MouseDown, blank, target: room);
            Pointer(EventType.MouseDrag, blank + delta, target: room);
            Pointer(EventType.MouseUp, blank + delta, target: room); yield return Wait();
            var orbit = Get<Vector2>("previewOrbit");
            float angle = horizontal ? Mathf.DeltaAngle(oldOrbit.x, orbit.x) : orbit.y - oldOrbit.y;
            Require(Mathf.Abs(angle) > 3 && Quaternion.Angle(oldRotation, camera.transform.rotation) > 3 &&
                JsonUtility.ToJson(Data) == beforeOrbit && Data.furniture[Get<int>("selected")] == target,
                (horizontal ? "Horizontal" : "Vertical") + " empty-space drag orbits the actual gallery camera without moving any furniture");
        }
        yield return Shot("catalog-room-drag-orbit");

        var instanceOrder = Data.furniture.Select(f => f.id).ToArray();
        var targetSnapshot = JsonUtility.ToJson(target);
        Press(Root.Q<Button>("catalog-delete")); yield return Wait();
        Require(Data.furniture.Select(f => f.id).SequenceEqual(siblings.Select(f => f.id)) &&
            Get<List<GameObject>>("models").Count == siblings.Length && Root.Q<Button>("catalog-undo").enabledInHierarchy,
            "The selected chair disappears from the room while its identical sibling remains");
        Press(Root.Q<Button>("catalog-undo")); yield return Wait();
        Require(Data.furniture.Select(f => f.id).SequenceEqual(instanceOrder) &&
            JsonUtility.ToJson(Data.furniture[Get<int>("selected")]) == targetSnapshot &&
            Invoke<Transform>("ModelFor", target) != null,
            "Undo restores the same selected instance, pose and list position");
        Press(Root.Q<Button>("catalog-delete")); yield return Wait();
        Require(Data.furniture.All(f => f.id != target.id) &&
            siblings.Select(f => JsonUtility.ToJson(f)).SequenceEqual(initialSiblings),
            "Deleting again leaves the other instances intact for saving and whole-layout AR");
    }
}
