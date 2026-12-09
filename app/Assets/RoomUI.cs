using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.UIElements;

public partial class RoomPrototype
{
    VisualElement page, footer, preview;
    Label notice;
    Image previewImage;
    PanelSettings uiPanel;
    RenderTexture previewTexture;
    const int FurniturePrecisionScreen = 18;
    bool sizeTab, renameFurniture;
    Label catalogSelection;
    Button catalogRotateLeft, catalogRotateRight, catalogDelete, catalogUndo;
    static bool WideDesign => Screen.width >= Screen.height * 1.25f;
    string lastMessage;
    float noticeUntil;

    void DrawFurnitureChoices(bool markSelection)
    {
        ScrollView choices = null;
        VisualElement grid = null;
        if (markSelection) {
            choices = new ScrollView(ScrollViewMode.Horizontal);
            choices.AddToClassList("furniture-strip");
            choices.verticalScrollerVisibility = ScrollerVisibility.Hidden;
            body.Add(choices);
        } else {
            grid = Box(body, "product-grid placed-grid");
        }
        var cardTapped = grid != null ? TrackCardTaps(grid) : null;
        var seenNames = new HashSet<string>();
        var duplicateNumbers = new Dictionary<string, int>();
        foreach (var item in data.furniture) {
            string name = item.name ?? "";
            if (!seenNames.Add(name)) duplicateNumbers[name] = 0;
        }
        for (int i = 0; i < data.furniture.Count; i++) {
            int index = i;
            var furniture = data.furniture[i];
            string label = furniture.name ?? "";
            if (duplicateNumbers.TryGetValue(label, out int number)) {
                duplicateNumbers[label] = number + 1;
                label = $"{label} {number + 1}";
            }
            if (furniture.removed) label += " · 제거 예정";
            if (grid != null) {
                AddPlacedCard(grid, furniture, label, index, cardTapped);
                continue;
            }
            var chip = Action(choices.contentContainer, label, () => { selected = index; Draw(); },
                i == selected ? "chip ar-furniture selected-furniture" : "chip ar-furniture");
            chip.name = "ar-choice-" + furniture.id;
            if (i == selected)
                choices.schedule.Execute(() => { if (chip.panel != null) choices.ScrollTo(chip); }).ExecuteLater(30);
        }
    }

    void AddPlacedCard(VisualElement grid, FurnitureData item, string title, int index, Func<bool> cardTapped)
    {
        var tile = Box(grid, "product-tile");
        var card = Action(tile, "", () => {
            if (cardTapped()) SelectPlacedFurniture(index);
        }, "product-choice placed-choice");
        card.name = "placed-" + item.id;
        card.userData = item;
        card.tooltip = title;
        var picture = Box(card, "product-picture");
        var sprite = catalogPreviews.FindPlaced(item, PlacedProduct(item));
        if (sprite != null) {
            var image = new Image { sprite = sprite, scaleMode = ScaleMode.ScaleToFit, pickingMode = PickingMode.Ignore };
            image.AddToClassList("product-render");
            picture.Add(image);
        } else {
            picture.Add(new RoomDiagram(item));
        }
        var delete = Action(picture, "삭제", () => {
            selected = data.furniture.IndexOf(item);
            if (selected >= 0) DeleteCatalogSelection();
        }, "picture-delete");
        delete.name = "delete-" + item.id;
        delete.RegisterCallback<ClickEvent>(e => e.StopPropagation());
        Label(card, title, "row-title").pickingMode = PickingMode.Ignore;
        Label(card, $"{item.w * 100:0.#} × {item.d * 100:0.#} × {item.h * 100:0.#} cm", "meta").pickingMode = PickingMode.Ignore;
        card.EnableInClassList("placed-selected", index == selected);
    }

    void SelectPlacedFurniture(int index)
    {
        if (index == selected || index < 0 || index >= data.furniture.Count) return;
        EndPreviewGesture();
        if (screen == 4) {
            var previous = SelectedFurniture;
            selected = index;
            if (previous != null) {
                body.Q<Button>("placed-" + previous.id)?.RemoveFromClassList("placed-selected");
                var model = ModelFor(previous);
                if (model != null) RefreshFurnitureTint(previous, model);
            }
            var current = SelectedFurniture;
            body.Q<Button>("placed-" + current.id)?.AddToClassList("placed-selected");
            var chosenModel = ModelFor(current);
            if (chosenModel != null) RefreshFurnitureTint(current, chosenModel);
            RefreshPreviewTools();
        } else {
            selected = index;
            RefreshEditorSelection();
        }
    }

    void Start()
    {
#if UNITY_ANDROID && !UNITY_EDITOR
        Application.targetFrameRate = 60;
#endif
#if UNITY_STANDALONE_OSX && !UNITY_EDITOR
        // Unity can restore the full-screen or landscape window saved by a previous build.
        if (Screen.fullScreen || Screen.width >= Screen.height)
            Screen.SetResolution(390, 780, FullScreenMode.Windowed);
#endif
        foreach (var c in FindObjectsByType<Camera>(FindObjectsSortMode.None)) c.gameObject.SetActive(false);
        cam = new GameObject("Design Camera").AddComponent<Camera>();
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = new Color(.91f, .90f, .87f);
        cam.depth = -1;
        screenCamera = new GameObject("UI Background Camera").AddComponent<Camera>();
        screenCamera.clearFlags = CameraClearFlags.SolidColor;
        screenCamera.backgroundColor = new Color(.969f, .965f, .949f);
        screenCamera.cullingMask = 0;
        var light = new GameObject("Sun").AddComponent<Light>();
        light.type = LightType.Directional;
        light.transform.rotation = Quaternion.Euler(45, -35, 0);
        world = new GameObject("Room").transform;
        var doc = gameObject.AddComponent<UIDocument>();
        var panel = ScriptableObject.CreateInstance<PanelSettings>();
        panel.scaleMode = PanelScaleMode.ScaleWithScreenSize;
        panel.referenceResolution = new Vector2Int(360, 780);
        panel.screenMatchMode = PanelScreenMatchMode.MatchWidthOrHeight;
        panel.match = 0;
        panel.themeStyleSheet = Resources.Load<ThemeStyleSheet>("RoomTheme");
        uiPanel = panel;
        doc.panelSettings = panel;
        root = doc.rootVisualElement;
        root.AddToClassList("app");
        root.style.unityFontDefinition = FontDefinition.FromFont(Resources.Load<Font>("Korean"));
        screen = RoleChoiceScreen;
        InitializeBackNavigation();
        message = "";
        root.RegisterCallback<GeometryChangedEvent>(_ => ApplySafeArea());
        Draw();
    }

    VisualElement Box(VisualElement parent, string cls)
    {
        var v = new VisualElement(); foreach (var c in cls.Split(' ')) v.AddToClassList(c); parent.Add(v); return v;
    }
    Label Label(VisualElement parent, string text, string cls = "copy")
    {
        var l = new Label(text); foreach (var c in cls.Split(' ')) l.AddToClassList(c); parent.Add(l); return l;
    }
    UnityEngine.UIElements.Button Action(VisualElement parent, string text, System.Action action, string cls = "secondary")
    {
        var b = new UnityEngine.UIElements.Button(action) { text = text };
        if (text == "도면 이미지 변경" || text == "추가" || text == "방 치수 수정" || text == "배치 검토" || text == "목록 새로고침" || text == "빈자리로 옮기기" || text == "이름 변경" || text == "이름 접기" || text == "가상 제거" || text == "가구 복원" || text == "상품 기본 크기로 복원" || text == "기준점 다시 지정") b.AddToClassList("outlined-action");
        b.AddToClassList("action"); foreach (var c in cls.Split(' ')) b.AddToClassList(c); parent.Add(b); if (text == "이전" || text == "목록") ConfigureNavigationIcon(b, text == "목록"); return b;
    }
    void ConfigureNavigationIcon(Button button, bool home)
    {
        button.AddToClassList("nav-icon");
        button.tooltip = home ? "목록" : "이전";
        var icon = new VisualElement { pickingMode = PickingMode.Ignore };
        icon.AddToClassList("nav-icon-drawing");
        button.Add(icon);
        icon.generateVisualContent += context => {
            var p = context.painter2D;
            p.strokeColor = button.resolvedStyle.color;
            p.lineWidth = 1.8f;
            p.lineCap = LineCap.Round;
            p.lineJoin = LineJoin.Round;
            float scale = Mathf.Min(icon.contentRect.width, icon.contentRect.height) / 24f;
            Vector2 Point(float x, float y) => icon.contentRect.position + new Vector2(x * scale, y * scale);
            p.BeginPath();
            if (home) {
                p.MoveTo(Point(4, 11)); p.LineTo(Point(12, 4)); p.LineTo(Point(20, 11));
                p.LineTo(Point(4, 11)); p.Stroke();
                p.BeginPath(); p.MoveTo(Point(7, 11)); p.LineTo(Point(7, 20));
                p.LineTo(Point(17, 20)); p.LineTo(Point(17, 11)); p.Stroke();
            } else {
                p.MoveTo(Point(19, 12)); p.LineTo(Point(5, 12));
                p.MoveTo(Point(11, 6)); p.LineTo(Point(5, 12)); p.LineTo(Point(11, 18)); p.Stroke();
            }
        };
    }
    void CenteredSymbol(VisualElement host, string symbol, Func<Color> color)
    {
        host.style.fontSize = 0;
        var glyph = new VisualElement { pickingMode = PickingMode.Ignore };
        glyph.AddToClassList("centered-symbol"); host.Add(glyph);
        glyph.generateVisualContent += context => {
            var rect = glyph.contentRect;
            var c = rect.center;
            float r = Mathf.Min(rect.width, rect.height) * .19f;
            var pen = context.painter2D;
            pen.strokeColor = color(); pen.lineWidth = 1.8f;
            pen.lineCap = LineCap.Round; pen.lineJoin = LineJoin.Round; pen.BeginPath();
            if (symbol == "plus") {
                pen.MoveTo(c + Vector2.left*r); pen.LineTo(c + Vector2.right*r);
                pen.MoveTo(c + Vector2.up*r); pen.LineTo(c + Vector2.down*r);
            } else if (symbol == "check") {
                pen.MoveTo(c + new Vector2(-r, 0)); pen.LineTo(c + new Vector2(-r*.25f,r*.65f)); pen.LineTo(c + new Vector2(r,-r*.65f));
            } else {
                pen.MoveTo(c + new Vector2(-r,-r)); pen.LineTo(c + new Vector2(r,r));
                pen.MoveTo(c + new Vector2(-r,r)); pen.LineTo(c + new Vector2(r,-r));
            }
            pen.Stroke();
        };
    }
    VisualElement projectDeleteDialog;
    void CloseProjectDeletion()
    {
        projectDeleteDialog?.RemoveFromHierarchy(); projectDeleteDialog = null;
        page?.SetEnabled(true); root.Q<Button>("project-delete")?.Focus();
    }
    void ConfirmProjectDeletion()
    {
        if (projectDeleteDialog != null || !File.Exists(PathName)) return;
        EndPreviewGesture(); page.SetEnabled(false);
        string projectId = data.projectId;
        var overlay = Box(root, "project-delete-overlay");
        projectDeleteDialog = overlay;
        var dialog = Box(overlay, "project-delete-dialog");
        Label(dialog, "현재 배치를\n삭제하시겠습니까?", "delete-dialog-title");
        Label(dialog, "저장된 프로젝트와 현재 편집 내용이 삭제됩니다.", "meta");
        var error = Label(dialog, "", "field-error"); error.style.display = DisplayStyle.None;
        var actions = Box(dialog, "delete-dialog-actions");
        var cancel = Action(actions, "취소", CloseProjectDeletion, "secondary"); cancel.name = "project-delete-cancel";
        Action(actions, "삭제", () => {
            try {
                // Restrict deletion to this project's direct save file and its own backups.
                if (projectId != data.projectId || string.IsNullOrEmpty(projectId) || Path.GetFileName(projectId) != projectId || projectId.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                    throw new IOException("Invalid project identifier");
                string file = Path.Combine(Application.persistentDataPath, projectId + ".json");
                foreach (string suffix in new[] { ".tmp", ".bak", "" }) if (File.Exists(file + suffix)) File.Delete(file + suffix);
                CloseProjectDeletion(); CancelPlanAnalysis(); ar?.End();
                deletedFurniture = null; deletionProject = null;
                data = new RoomData(); selected = 0; dirty = false; draftScreen = 10;
                screenHistory.Clear(); ShowScreen(1); message = "프로젝트를 삭제했습니다.";
            } catch (Exception) {
                error.text = "삭제하지 못했습니다. 저장 공간과 파일 접근 권한을 확인한 뒤 다시 시도해 주세요.";
                error.style.display = DisplayStyle.Flex;
            }
        }, "danger").name = "project-delete-confirm";
        overlay.RegisterCallback<KeyDownEvent>(e => {
            if (e.keyCode == KeyCode.Escape) { CloseProjectDeletion(); e.StopPropagation(); }
            if (e.keyCode == KeyCode.Tab) { if (cancel.focusController.focusedElement == cancel) dialog.Q<Button>("project-delete-confirm").Focus(); else cancel.Focus(); e.StopPropagation(); e.PreventDefault(); }
        });
        cancel.Focus();
    }
    void ConfigureLinkInput(TextField input)
    {
        input.multiline = false;
        input.AddToClassList("link-input");
        Vector2 start = Vector2.zero;
        int pointer = -1, startCursor = 0;
        bool dragging = false;
        input.RegisterCallback<PointerDownEvent>(e => {
            if (!e.isPrimary || e.button != 0) return;
            pointer = e.pointerId; start = e.position; dragging = false;
            startCursor = input.cursorIndex;
        }, TrickleDown.TrickleDown);
        input.RegisterCallback<PointerMoveEvent>(e => {
            if (e.pointerId != pointer) return;
            Vector2 delta = (Vector2)e.position - start;
            if (!dragging) {
                if (Mathf.Abs(delta.y) > Mathf.Abs(delta.x)) { pointer = -1; return; }
                if (Mathf.Abs(delta.x) < 8) return;
                startCursor = input.cursorIndex;
                dragging = true; input.CapturePointer(pointer);
            }
            // Move the caret without modifying the URL; the native single-line field
            // scrolls it into view and retains normal tap/keyboard editing.
            int cursor = Mathf.Clamp(startCursor - Mathf.RoundToInt(delta.x / 8f), 0, input.value.Length);
            input.SelectRange(cursor, cursor);
            e.StopImmediatePropagation();
        }, TrickleDown.TrickleDown);
        input.RegisterCallback<PointerUpEvent>(e => {
            if (e.pointerId != pointer) return;
            if (dragging) { input.ReleasePointer(pointer); e.StopImmediatePropagation(); }
            pointer = -1; dragging = false;
        }, TrickleDown.TrickleDown);
        input.RegisterCallback<PointerCaptureOutEvent>(e => { if (dragging && e.target == input) { pointer = -1; dragging = false; } });
    }
    void Text(string text) => Label(body, text);
    void Number(string label, float value, Action<float> change) =>
        NumberField(label, value, v => { change(v); return true; });

    void NumberField(string label, float value, Func<float, bool> change)
    {
        var wrap = Box(body, "field"); Label(wrap, label, "field-label");
        var f = new FloatField { name = label, value = value, isDelayed = true }; f.AddToClassList("input"); wrap.Add(f);
        var error = Label(wrap, "", "field-error"); error.style.display = DisplayStyle.None;
        f.RegisterValueChangedCallback(e => {
            if (screen == 8 && !ARCanEdit) { f.SetValueWithoutNotify(e.previousValue); message = "추적과 기준점을 다시 확인해 주세요."; return; }
            if (float.IsNaN(e.newValue) || float.IsInfinity(e.newValue)) {
                f.SetValueWithoutNotify(e.previousValue);
                error.text = "유효한 숫자를 입력하세요.";
                error.style.display = DisplayStyle.Flex; return;
            }
            error.style.display = DisplayStyle.None;
            if (!change(e.newValue)) { f.SetValueWithoutNotify(e.previousValue); return; }
            dirty = true; Rebuild(); body?.Q<RoomDiagram>()?.MarkDirtyRepaint();
            // Show the model's accepted value after its existing range clamp.
            RefreshAcceptedValue(f, label); SyncPoseFields();
        });
        f.RegisterCallback<FocusInEvent>(_ => wrap.schedule.Execute(() => {
            var scroll = wrap.GetFirstAncestorOfType<ScrollView>(); scroll?.ScrollTo(wrap);
        }).ExecuteLater(250));
    }
    void RefreshAcceptedValue(FloatField field, string label)
    {
        if (screen == 2) {
            if (label.StartsWith("너비")) field.SetValueWithoutNotify(data.w);
            if (label.StartsWith("깊이")) field.SetValueWithoutNotify(data.d);
            if (label.StartsWith("높이")) field.SetValueWithoutNotify(data.h);
        } else if (screen == FurniturePrecisionScreen && SelectedFurniture != null) {
            var f = data.furniture[selected];
            if (label.StartsWith("너비")) field.SetValueWithoutNotify(f.w);
            if (label.StartsWith("깊이")) field.SetValueWithoutNotify(f.d);
            if (label.StartsWith("높이")) field.SetValueWithoutNotify(f.h);
        }
    }
    void Name(string label, string value, Action<string> change)
    {
        var wrap = Box(body, "field"); Label(wrap, label, "field-label");
        var f = new TextField { value = value }; f.AddToClassList("input"); wrap.Add(f);
        f.RegisterValueChangedCallback(e => { change(e.newValue); dirty = true; });
        f.RegisterCallback<FocusInEvent>(_ => wrap.schedule.Execute(() => {
            wrap.GetFirstAncestorOfType<ScrollView>()?.ScrollTo(wrap);
        }).ExecuteLater(250));
    }
    void Draw()
    {
#if (UNITY_ANDROID || UNITY_IOS) && !UNITY_EDITOR
        ApplyMobileAROrientation();
#endif
        float catalogOffset = screen == 3 ? page?.Q<ScrollView>("catalog-scroll")?.scrollOffset.y ?? 0 : 0;
        EndPreviewGesture(); rotationSlider = null; orbitToggle = null;
        catalogSelection = null;
        catalogRotateLeft = catalogRotateRight = catalogDelete = catalogUndo = null;
        if (screen >= 6 && screen <= 8) { ARScreen(); return; }
        root.RemoveFromClassList("ar-mode");
        root.RemoveFromClassList("ar-rehearsal");
        root.Clear(); preview = null; previewImage = null;
        page = Box(root, "page");
        var header = Box(page, "header");
        NavigationButtons(header);
        var titles = new[] { "Room-AR", "내 공간", "방 구성", "가구 추가", "배치 편집", "검토 · 저장", "AR 준비", "기준점 맞추기", "AR 확인 · 수정", "결과 요약", "방 구성 방법", "도면 입력", "변경 사항", "실제 공간에서 보기", "방 모양 선택", "방 크기 조절", "문과 창문 배치", "판매자 등록", "가구 정보 수정" };
        Label(header, titles[screen], "title");
        if (screen == 4 && File.Exists(PathName))
            Action(header, "삭제", ConfirmProjectDeletion, "project-delete").name = "project-delete";
        status = Label(page, "", "status");
        if (screen != 1) status.style.display = DisplayStyle.None;
        notice = Label(page, "", "notice"); notice.style.display = DisplayStyle.None;


        VisualElement sourceControls = null;
        var scroll = new ScrollView(ScrollViewMode.Vertical);
        scroll.AddToClassList("content-scroll"); scroll.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
        if (screen == 3) {
            page.AddToClassList("gallery-page");
            var workspace = Box(page, "catalog-workspace");
            scroll.name = "catalog-scroll";
            scroll.AddToClassList("catalog-sidebar");
            workspace.Add(scroll);
            var stage = Box(WideDesign ? workspace : scroll.contentContainer, "catalog-stage");
            if (WideDesign) workspace.Insert(0, stage);
            AddPreview(stage, true);
            preview.AddToClassList("catalog-room");
            preview.name = "catalog-room-preview";
            CatalogSelectionTools(stage);
            sourceControls = Box(scroll.contentContainer, "catalog-controls");
            body = Box(scroll.contentContainer, "catalog-content");
            // Keep the same preview, controls and scroll view across a window resize.
            workspace.RegisterCallback<GeometryChangedEvent>(_ => {
                var parent = WideDesign ? workspace : scroll.contentContainer;
                if (stage.parent == parent) return;
                EndPreviewGesture();
                parent.Insert(0, stage);
            });
            if (catalogOffset > 0) {
                void RestoreScroll(GeometryChangedEvent e) {
                    scroll.contentContainer.UnregisterCallback<GeometryChangedEvent>(RestoreScroll);
                    scroll.schedule.Execute(() => scroll.scrollOffset = new Vector2(0, catalogOffset));
                }
                scroll.contentContainer.RegisterCallback<GeometryChangedEvent>(RestoreScroll);
            }
        } else {
            page.Add(scroll);
            if (screen == 4) {
                scroll.name = "placement-scroll";
                scroll.AddToClassList("placement-scroll");
                DrawPlacementPreview(scroll.contentContainer);
                body = Box(scroll.contentContainer, "placement-content");
            } else body = scroll.contentContainer;
        }
        body.AddToClassList("content");
        footer = Box(page, "footer");
        switch (screen) {
            case RoleChoiceScreen: DrawRoleChoice(); break;
            case SellerScreen: DrawSellerEntry(); break;
            case FurniturePrecisionScreen:
                if (SelectedFurniture != null) {
                    Label(body, SelectedFurniture.name, "section-title");
                    FurnitureDetailFields(SelectedFurniture);
                }
                Action(footer, "배치로 돌아가기", GoToPlacementAfterSetup, "primary");
                break;
            case 1: Home(); break;
            case 2: RoomForm(); break;
            case 3: FurnitureTypes(sourceControls); break;
            case 4: EditorForm(); break;
            case 5: ReviewScreen(); break;
            case 9: ReviewScreen(); break;
            case 10: RoomInputChoice(); break;
            case 11: PlanInput(); break;
            case 12: LeaveScreen(); break;
            case 13: ARModePicker(); break;
            case 14:
                ManualShapeUI();
                Name("프로젝트명", data.name, value => data.name = value);
                if (screenHistory.Count == 0 || screenHistory[screenHistory.Count - 1] != 10)
                    Action(body, "구성 방법 다시 선택", () => Go(10), "text-action");
                break;
            case 15: ManualDimensionsUI(); break;
            case 16: ManualOpeningsUI(); break;
        }
        Rebuild(); ApplySafeArea();
    }
    void DrawPlacementPreview(VisualElement parent)
    {
        var toolbar = Box(parent, "toolbar");
        var mode = Box(toolbar, "segments");
        Action(mode, "평면", () => { top = true; orbitMode = false; Draw(); }, top ? "segment selected" : "segment");
        Action(mode, "3D", () => { top = false; Draw(); }, !top ? "segment selected" : "segment");
        if (!top) AddViewOptions(parent, toolbar);
        Label(toolbar, $"{data.w:0.##} × {data.d:0.##} m", "meta");
        AddPreview(parent, true); PreviewTools(parent);
    }

    void Home()
    {
        BuyerPhotoEntry(body);
        if (dirty) {
            Label(body, "작성 중인 프로젝트가 있습니다", "section-title");
            Label(body, data.name, "row-title");
            Text("이전 화면으로 돌아와도 입력한 방 정보와 가구 배치는 유지됩니다.");
            Action(body, "작성 중인 프로젝트 계속", ResumeDraft, "primary");
            Action(body, "저장하고 목록 보기", () => { if (Save()) Draw(); }, "secondary");
            Action(body, "저장 여부 선택 후 목록 보기", () => ConfirmLeave(false), "text-action");
            Action(footer, "새 프로젝트", StartProject, "secondary");
            return;
        }
        Action(body, "샘플 방 체험", () => {
            var sample = CreateSampleRoom();
            if (sample == null) { PlacementNotice("샘플에 필요한 책상과 의자 모델을 찾을 수 없습니다."); return; }
            data = sample; selected = 0; dirty = true;
            ResetPreviewFraming(); top = false; Go(4);
        }, "secondary");
        Label(body, "저장한 프로젝트", "section-title");
        int count = 0;
        foreach (var file in Directory.GetFiles(Application.persistentDataPath, "*.json")) {
            try {
                var saved = JsonUtility.FromJson<RoomData>(File.ReadAllText(file));
                if (saved == null || saved.schemaVersion != 1) continue;
                if(saved.floorplan!=null && !string.IsNullOrEmpty(saved.floorplan.schema))FloorplanGeometry.Validate(saved.floorplan);
                var b = Action(body, "", () => {
                    data = saved; dirty = false; selected = 0; screenHistory.Clear();
                    Go(HasAnalyzedPlan && !data.planScaleConfirmed ? 2 : 4);
                }, "project-row");
                b.name = "saved-room-" + saved.projectId;
                b.Add(new RoomDiagram(saved)); Label(b, saved.name, "row-title");
                count++;
            } catch { }
        }
        if (count == 0) {
            var empty = Box(body, "empty"); empty.Add(new RoomDiagram(new RoomData()));
            Label(empty, "아직 저장한 공간이 없어요", "row-title");
            Label(empty, "첫 방을 만들거나 샘플로 시작해 보세요.", "meta");
        }
        Label(body, "프로젝트는 이 기기에 저장됩니다.", "meta");
        Action(footer, "새 프로젝트", StartProject, "primary");
    }
    void RoomForm()
    {
        if (!HasAnalyzedPlan) AddPlanPreview(body);
        Action(body, "도면 이미지 변경", () => Go(11), "text-action");
        Name("프로젝트명", data.name, v => data.name = v);

        if (HasAnalyzedPlan) { PlanCalibrationForm(); return; }
        Label(body, "도면 입력 화면에서 AI 분석을 완료해 주세요.", "note");
        Action(footer, "도면 입력으로", () => Go(11), "primary");
    }
    void FurnitureTypes(VisualElement controls)
    {
        var sources = Box(controls, "segments add-sources");
        SourceTab("제품 목록", FurnitureSource.Catalog);
        SourceTab("상품 링크", FurnitureSource.Link);
        SourceTab("사진 가구", FurnitureSource.Photo);
        SourceTab("기본 가구", FurnitureSource.Basic);

        void SourceTab(string title, FurnitureSource source)
        {
            Action(sources, title, () => {
                if (furnitureSource == source) return;
                furnitureSource = source;
                Draw();
            }, furnitureSource == source ? "segment selected" : "segment");
        }

        Action(footer, "배치 편집으로", () => Go(4), "primary");
        if (furnitureSource == FurnitureSource.Catalog) { CatalogUI(controls); return; }
        if (furnitureSource == FurnitureSource.Photo) {
            BuyerPhotoEntry(body);
            DrawBuyerPhotoLibrary(body);
            AddRegistrySettings(body);
            return;
        }
        if (furnitureSource == FurnitureSource.Link) {
            ProductLinkUI();
            AddRegistrySettings(body);
            return;
        }

        Label(body, "치수를 직접 입력할 가구를 선택하세요.", "meta");
        foreach (var type in new[] { "책상", "의자", "침대" }) {
            var t = type;
            var b = Action(body, "", () => {
                AddPlacedFurniture(new FurnitureData { name = t, type = t, w = t == "의자" ? .5f : 1.2f, d = t == "침대" ? 2 : .6f, h = t == "침대" ? .4f : .8f });
            }, "project-row");
            b.AddToClassList("catalog-row"); b.Add(new RoomDiagram(t)); var details = Box(b, "catalog-details"); Label(details, t, "row-title");
            Label(details, t == "책상" ? "상판과 다리로 구성" : t == "의자" ? "좌판, 등받이와 다리로 구성" : "기본 침대 형상", "meta");
        }
        Label(body, "기본 치수는 추정값입니다. 제품 정보나 실측값으로 확인해 주세요.", "note");
    }
    void CatalogSelectionTools(VisualElement stage)
    {
        previewHint = Label(stage, "", "catalog-gesture-hint");
        var row = Box(stage, "catalog-selection-bar");
        catalogSelection = Label(row, "", "catalog-selection-name");
        catalogSelection.name = "catalog-selection";
        catalogRotateLeft = Action(row, "−15°", () => RotateSelected(-15), "catalog-tool");
        catalogRotateRight = Action(row, "+15°", () => RotateSelected(15), "catalog-tool");
        catalogRotateLeft.name = "catalog-rotate-left";
        catalogRotateRight.name = "catalog-rotate-right";
        catalogDelete = Action(row, "삭제", DeleteCatalogSelection, "catalog-tool delete-tool");
        catalogDelete.name = "catalog-delete";
        catalogUndo = Action(row, "되돌리기", UndoCatalogDeletion, "catalog-tool");
        catalogUndo.name = "catalog-undo";
        UpdateCatalogSelection();
    }

    void UpdateCatalogSelection()
    {
        if (screen != 3 || catalogSelection == null) return;
        var item = SelectedFurniture;
        catalogSelection.text = item == null ? "선택한 가구 없음" : item.name;
        catalogSelection.tooltip = catalogSelection.text;
        catalogRotateLeft.SetEnabled(item != null && !item.removed);
        catalogRotateRight.SetEnabled(item != null && !item.removed);
        catalogDelete.SetEnabled(item != null);
        catalogUndo.style.display = CanUndoCatalogDeletion ? DisplayStyle.Flex : DisplayStyle.None;
        catalogUndo.SetEnabled(CanUndoCatalogDeletion);
    }

    void EditorForm()
    {
        rotationSlider = null;
        var heading = Box(body, "section-row");
        Label(heading, $"가구 {data.furniture.Count}개", "section-title");
        Action(heading, "추가", () => Go(3), "nav");

        if (data.furniture.Count == 0) {
            Label(body, "가구를 추가해 배치를 시작하세요.", "meta");
        } else {
            selected = Mathf.Clamp(selected, 0, data.furniture.Count - 1);
            DrawFurnitureChoices(false);
        }

        if (HasAnalyzedPlan) PlanPlacementTools();
        var roomActions = Box(body, "section-row editor-secondary-actions");
        Action(roomActions, "방 치수 수정", EditRoomSetup, "nav");
        Action(roomActions, "배치 검토", () => Go(5), "nav");

        footer.AddToClassList("placement-footer");
        if (CanUndoCatalogDeletion) {
            var actions = Box(footer, "placed-edit-actions");
            if (CanUndoCatalogDeletion)
                Action(actions, "삭제 되돌리기", UndoCatalogDeletion, "placed-undo").name = "editor-undo";
        }
        var saveActions = Box(footer, "footer-actions");
        Action(saveActions, "기기에 저장", () => { if (Save()) RefreshEditorSelection(); }, "secondary");
        Action(saveActions, "AR로 확인", RequestAR, "primary");
    }
    void FurnitureDetailFields(FurnitureData f)
    {
        var tabs = Box(body, "segments");
        Action(tabs, "위치 · 회전", () => { sizeTab = false; RefreshEditorSelection(); }, !sizeTab ? "segment selected" : "segment");
        Action(tabs, "크기", () => { sizeTab = true; RefreshEditorSelection(); }, sizeTab ? "segment selected" : "segment");
        if (sizeTab) {
            NumberField("너비 (m)", f.w, v => SetFurnitureSize(f, Mathf.Clamp(v, .1f, 10), f.d, f.h));
            NumberField("깊이 (m)", f.d, v => SetFurnitureSize(f, f.w, Mathf.Clamp(v, .1f, 10), f.h));
            NumberField("높이 (m)", f.h, v => SetFurnitureSize(f, f.w, f.d, Mathf.Clamp(v, .1f, 5)));
            var product = PlacedProduct(f);
            Label(body, product != null && product.HasVisualMesh ? "크기를 바꾸면 3D 모델에도 반영됩니다." : "가구 유형별 기본 형상입니다.", "meta");
            if (product != null) {
                if (!string.IsNullOrEmpty(product.sizeNote)) Label(body, product.sizeNote, "note");
                if (!string.IsNullOrEmpty(product.geometryNote)) Label(body, product.geometryNote, "meta");
                if (!string.IsNullOrEmpty(product.componentNote)) Label(body, product.componentNote, "meta");
                if (product.type == "침대" && !product.HasVisualMesh) Label(body, "프레임 단독 치수", "meta");
                Action(body, "상품 기본 크기로 복원", () => {
                    var defaults = product.Place();
                    if (!SetFurnitureSize(f, defaults.w, defaults.d, defaults.h)) return;
                    dirty = true; Draw();
                }, "text-action");
            }
        } else {
            var destination = body;
            body = Box(destination, "field-row");
            NumberField("가로 X (m)", f.x, v => SetFurniturePose(f, v, f.z, f.yaw));
            NumberField("세로 Z (m)", f.z, v => SetFurniturePose(f, f.x, v, f.yaw));
            body = destination;
            NumberField("회전 (°)", f.yaw, v => SetFurniturePose(f, f.x, f.z, v));
            AddRotationControls();
            Action(body, "빈자리로 옮기기", () => MoveToFreeSpace(f), "text-action").SetEnabled(!f.removed);
        }
        var actions = Box(body, "section-row editor-secondary-actions");
        Action(actions, renameFurniture ? "이름 접기" : "이름 변경", () => { renameFurniture = !renameFurniture; RefreshEditorSelection(); }, "nav");
        Action(actions, f.removed ? "가구 복원" : "가상 제거", () => {
            if (f.removed && OverlapsPlacedFurniture(f)) {
                PlacementNotice("복원할 위치에 다른 가구가 있습니다. 위치를 바꾼 뒤 복원해 주세요.");
                return;
            }
            f.removed = !f.removed; dirty = true; Draw();
        }, "nav");
        if (renameFurniture) Name("선택한 가구", f.name, v => f.name = v);
    }
    void MoveToFreeSpace(FurnitureData item)
    {
        var current = new Vector2(item.x, item.z);
        if (FurnitureInsideRoom(item) && !OverlapsPlacedFurniture(item)) {
            PlacementNotice("이 가구는 이미 빈자리에 있습니다.");
            return;
        }
        if (!TryFindFreePlacement(item, current, out var target)) {
            PlacementNotice("이 가구가 들어갈 빈자리를 찾지 못했습니다.");
            return;
        }
        ApplyFurniturePose(item, ModelFor(item), target.x, target.y, item.yaw);
    }
    void ReviewHeading(VisualElement parent, string title, bool confirmed)
    {
        var heading = Box(parent, "review-heading");
        Label(heading, title, "review-title");
        var icon = Label(heading, confirmed ? "✓" : "×", confirmed ? "review-state confirmed" : "review-state");
        icon.tooltip = confirmed ? "확인됨" : "미확인";
        CenteredSymbol(icon, confirmed ? "check" : "cross", () => confirmed ? new Color(.094f,.46f,.306f) : new Color(.757f,.231f,.231f));
    }
    void ReviewScreen()
    {
        body.Add(new RoomDiagram(data));
        Label(body, "확인할 항목", "section-title");
        foreach (var line in Review().Split('\n')) {
            var parts = line.Split(new[] { ": " }, 2, StringSplitOptions.None);
            var item = Box(body, "review-row");
            if (parts.Length == 2) {
                bool shape = parts[0] == "형상·치수";
                bool collision = parts[0] == "부위 충돌·문·통로·착석 공간";
                if (shape || collision) ReviewHeading(item, shape ? "형상·치수" : "충돌 검사", false);
                else Label(item, parts[0], "review-title");
                Label(item, shape ? "AI 생성 메시 또는 기본 형상\n추정 치수는 실측 확인 필요" : parts[1], "meta");
            } else Label(item, line, "meta");
        }
        bool confirmed = !dirty && data.arRevision > 0 && data.arRevision == data.layoutRevision;
        var arReview = Box(body, "review-row");
        ReviewHeading(arReview, "AR 확인", confirmed);
        Label(arReview, confirmed ? "확인됨" : "미확인", "meta");
        Label(body, "검토 결과와 AR 확인 여부는 별개입니다. 추정 치수는 실제 값으로 확인해 주세요.", "note");
        if (screen == 5 && SelectedFurniture != null)
            Action(body, "가구 정보 수정", () => {
                sizeTab = false; renameFurniture = false; Go(FurniturePrecisionScreen);
            }, "text-action");
        Action(body, "배치 편집으로", () => Go(4), "text-action");
        Label(body, "앱 데이터를 삭제하면 저장한 프로젝트도 삭제됩니다.", "meta");
        footer.AddToClassList("footer-actions");
        Action(footer, "기기에 저장", () => Save(), "secondary");
        Action(footer, "AR로 확인", RequestAR, "primary");
    }
    void AddPreview(VisualElement parent, bool editor)
    {
        preview = Box(parent, editor ? "preview editor-preview" : "preview form-preview");
        previewImage = new Image { scaleMode = ScaleMode.StretchToFill, pickingMode = PickingMode.Ignore };
        previewImage.AddToClassList("preview-image"); preview.Add(previewImage);
        preview.RegisterCallback<GeometryChangedEvent>(_ => ResizePreview());
        if (editor) BindPreviewInput();
        ResizePreview();
    }
    void ResizePreview()
    {
        if (preview == null || previewImage == null || cam == null) return;
        var r = preview.contentRect;
        if (r.width < 1 || r.height < 1 || float.IsNaN(r.width)) return;
        int w = Mathf.Clamp(Mathf.CeilToInt(r.width * 2), 64, 1600), h = Mathf.Clamp(Mathf.CeilToInt(r.height * 2), 64, 1200);
        if (previewTexture == null || previewTexture.width != w || previewTexture.height != h) {
            cam.targetTexture = null;
            if (previewTexture != null) { previewTexture.Release(); Destroy(previewTexture); }
            previewTexture = new RenderTexture(w, h, 24); previewTexture.Create();
        }
        cam.targetTexture = previewTexture; previewImage.image = previewTexture; cam.rect = new Rect(0, 0, 1, 1);
        cam.aspect = r.width / r.height;
        if (HasAnalyzedPlan) UpdatePreviewCamera();
    }
    void ApplySafeArea()
    {
        if (root == null || uiPanel == null || Screen.width <= 0 || Screen.height <= 0) return;
        bool wide = OnCameraScreen && Screen.width > Screen.height;
        bool wideDesign = !OnCameraScreen && WideDesign;
        var resolution = wide ? new Vector2Int(780, 360) :
            wideDesign ? new Vector2Int(1000, 680) : new Vector2Int(360, 780);
        if (uiPanel.referenceResolution != resolution) {
            uiPanel.referenceResolution = resolution;
            uiPanel.match = wide || wideDesign ? 1f : 0f;
        }
        root.EnableInClassList("ar-landscape", wide);
        root.EnableInClassList("wide-design", wideDesign);
        float scale = wide || wideDesign ? (float)resolution.y / Screen.height : (float)resolution.x / Screen.width;
        var safe = Screen.safeArea;
        root.style.paddingTop = (Screen.height - safe.yMax) * scale;
        root.style.paddingLeft = safe.xMin * scale;
        root.style.paddingRight = (Screen.width - safe.xMax) * scale;
        float keyboard = TouchScreenKeyboard.visible ? TouchScreenKeyboard.area.height : 0;
        root.style.paddingBottom = Mathf.Max(safe.yMin, keyboard) * scale;
        root.EnableInClassList("keyboard-open", TouchScreenKeyboard.visible);
    }
    void Update()
    {
        PollBackNavigation();
        ApplySafeArea();
        RefreshARUI();
        if (status != null) status.text = screen == 1 ? "프로젝트 보관함" : data.name + "  ·  " + (dirty ? "미저장 변경" : "저장본 v" + data.layoutRevision);
        if (message != lastMessage) { lastMessage = message; noticeUntil = Time.unscaledTime + 6; }
        if (notice != null) {
            notice.text = message;
            bool persistent = message.Contains("실패") || message.Contains("입력") || message.Contains("저장하거나");
            notice.style.display = !string.IsNullOrEmpty(message) && (persistent || Time.unscaledTime < noticeUntil) ? DisplayStyle.Flex : DisplayStyle.None;
        }
    }
    void OnDestroy()
    {
        DisposeBackNavigation();
#if UNITY_EDITOR_OSX || UNITY_STANDALONE_OSX
        phoneClosed = true; StopRelay();
        CloseSellerService();
#endif
        EndPreviewGesture(); CancelPlanAnalysis(); ReleasePlanAssets(); ReleaseAnalyzedPlanAssets();
        catalogPreviews.Dispose();
        FurnitureVisualMeshes.ClearCache();
        if (previewTexture != null) { previewTexture.Release(); Destroy(previewTexture); }
    }
}


