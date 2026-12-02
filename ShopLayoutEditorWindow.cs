#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Soda > Shop Layout Editor. A scaled picture of the shop panel where every shop element (offer slots,
/// always-sell slots, pack slots, buttons, texts) is a box you drag into place, plus resizable section
/// boxes ("Additives", "Packs"...) drawn behind them in game. Saves into a ShopLayout asset, which
/// ShopMenuController uses through its Layout field.
///
/// Controls: drag a box to move it, drag a section's bottom-right corner to resize it, arrow keys nudge
/// the selection (Shift = one grid step), Delete removes the selected section.
/// </summary>
public class ShopLayoutEditorWindow : EditorWindow
{
    private const string DefaultLayoutPath = "Assets/Soda/ShopLayout.asset";
    private const float SidebarWidth = 270f;
    private const float HandleSize = 12f;

    private ShopLayout _layout;
    private ShopMenuController _shop;

    private int _selPlacement = -1;
    private int _selSection = -1;
    private bool _snap = true;
    private float _grid = 20f;
    private Vector2 _sideScroll;

    private enum DragMode { None, Move, Resize }
    private DragMode _drag;
    private Vector2 _dragMouseStart, _dragPosStart, _dragSizeStart;

    // Canvas mapping for the current repaint.
    private Rect _view;
    private float _zoom = 1f;
    private float _arrangeOverflow; // how far the last auto-arrangement ran past the panel's bottom (0 = fits)

    [MenuItem("Soda/Shop Layout Editor")]
    public static void Open()
    {
        var win = GetWindow<ShopLayoutEditorWindow>("Shop Layout");
        win.minSize = new Vector2(820f, 480f);
    }

    private void OnEnable() => AutoFind();
    private void OnHierarchyChange() { if (_shop == null) AutoFind(); Repaint(); }

    private void AutoFind()
    {
        if (_shop == null) _shop = FindObjectOfType<ShopMenuController>();
        if (_layout == null && _shop != null) _layout = _shop.layout;
        if (_layout == null) _layout = AssetDatabase.LoadAssetAtPath<ShopLayout>(DefaultLayoutPath);
        if (_layout == null)
        {
            var guids = AssetDatabase.FindAssets("t:ShopLayout");
            if (guids.Length > 0) _layout = AssetDatabase.LoadAssetAtPath<ShopLayout>(AssetDatabase.GUIDToAssetPath(guids[0]));
        }
    }

    // ---------- Counts / sizes taken from the scene ----------

    private ShopManager ShopManager
    {
        get
        {
            if (_shop != null && _shop.roundManager != null && _shop.roundManager.shopManager != null)
                return _shop.roundManager.shopManager;
            return FindObjectOfType<ShopManager>();
        }
    }

    private int MaxOffers => ShopManager != null ? Mathf.Max(ShopManager.offerCount, ShopManager.maxOfferCount) : 4;
    private int BaseOffers => ShopManager != null ? ShopManager.offerCount : 4;
    private int AlwaysSellCount => _shop != null && _shop.alwaysSellSlots != null ? _shop.alwaysSellSlots.Count : 0;
    private int PackSlots => ShopManager != null ? ShopManager.packOfferCount : 2;

    private int CountFor(ShopElement el)
    {
        switch (el)
        {
            case ShopElement.Offer: return MaxOffers;
            case ShopElement.AlwaysSell: return AlwaysSellCount;
            case ShopElement.Pack: return PackSlots;
            default: return 1;
        }
    }

    /// <summary>Unscaled size of an element in layout units (before the placement's own scale).</summary>
    private Vector2 BaseSize(ShopElement el)
    {
        switch (el)
        {
            case ShopElement.Offer:
            case ShopElement.AlwaysSell:
            {
                Vector2 size = new Vector2(200f, 280f);
                float scale = 1.3f;
                if (_shop != null)
                {
                    scale = _shop.offerCardScale;
                    if (_shop.offerCardPrefab != null) size = ((RectTransform)_shop.offerCardPrefab.transform).sizeDelta;
                }
                return size * scale;
            }
            case ShopElement.Pack:
            {
                Vector2 size = new Vector2(220f, 300f);
                float scale = 1f;
                if (_shop != null)
                {
                    scale = _shop.packCardScale;
                    size = _shop.packCardPrefab != null ? ((RectTransform)_shop.packCardPrefab.transform).sizeDelta : _shop.defaultPackCardSize;
                }
                return size * scale;
            }
            case ShopElement.RerollButton: return SceneSize(_shop != null && _shop.rerollButton != null ? _shop.rerollButton.transform : null, new Vector2(260f, 64f));
            case ShopElement.ContinueButton: return SceneSize(_shop != null && _shop.skipButton != null ? _shop.skipButton.transform : null, new Vector2(260f, 64f));
            case ShopElement.CoinsText: return SceneSize(_shop != null && _shop.coinsText != null ? _shop.coinsText.transform : null, new Vector2(700f, 70f));
            case ShopElement.NextRequirementText: return SceneSize(_shop != null && _shop.nextRequirementText != null ? _shop.nextRequirementText.transform : null, new Vector2(500f, 50f));
            case ShopElement.SkipInfoText: return SceneSize(_shop != null && _shop.skipStreakText != null ? _shop.skipStreakText.transform : null, new Vector2(500f, 50f));
            default: return new Vector2(200f, 60f);
        }
    }

    private static Vector2 SceneSize(Transform t, Vector2 fallback)
    {
        var rt = t as RectTransform;
        if (rt == null) return fallback;
        var size = rt.rect.size;
        return size.x > 1f && size.y > 1f ? Vector2.Scale(size, rt.localScale) : fallback;
    }

    private static Color ElementColor(ShopElement el)
    {
        switch (el)
        {
            case ShopElement.Offer: return new Color(0.30f, 0.60f, 0.95f);
            case ShopElement.AlwaysSell: return new Color(0.55f, 0.40f, 0.95f);
            case ShopElement.Pack: return new Color(0.95f, 0.55f, 0.20f);
            case ShopElement.RerollButton:
            case ShopElement.ContinueButton: return new Color(0.35f, 0.80f, 0.45f);
            default: return new Color(0.85f, 0.85f, 0.85f);
        }
    }

    // ---------- GUI ----------

    private void OnGUI()
    {
        DrawTopBar();
        if (_layout == null)
        {
            EditorGUILayout.HelpBox("Pick a Shop Layout asset above, or create one.", MessageType.Info);
            if (GUILayout.Button("Create Shop Layout", GUILayout.Height(30))) CreateLayout();
            return;
        }

        EditorGUILayout.BeginHorizontal();
        Rect canvas = GUILayoutUtility.GetRect(200f, 200f, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
        DrawCanvas(canvas);
        DrawSidebar();
        EditorGUILayout.EndHorizontal();

        HandleKeys();
    }

    private void DrawTopBar()
    {
        EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);
        _layout = (ShopLayout)EditorGUILayout.ObjectField(_layout, typeof(ShopLayout), false, GUILayout.Width(220));
        _shop = (ShopMenuController)EditorGUILayout.ObjectField(_shop, typeof(ShopMenuController), true, GUILayout.Width(220));
        if (GUILayout.Button("New", EditorStyles.toolbarButton, GUILayout.Width(40))) CreateLayout();
        GUILayout.FlexibleSpace();
        _snap = GUILayout.Toggle(_snap, "Snap", EditorStyles.toolbarButton, GUILayout.Width(44));
        _grid = Mathf.Max(1f, EditorGUILayout.FloatField(_grid, EditorStyles.toolbarTextField, GUILayout.Width(36)));
        EditorGUILayout.EndHorizontal();

        if (_layout == null) return;

        EditorGUILayout.BeginHorizontal(EditorStyles.toolbar);
        if (GUILayout.Button(new GUIContent("Add Missing Slots", "Adds a box for every slot/button the shop has that this layout doesn't place yet."), EditorStyles.toolbarButton))
            AddMissing();
        if (GUILayout.Button(new GUIContent("Auto-Arrange", "Lays everything out in rows: full-size cards on top (as many per row as fit), packs below, buttons bottom-right."), EditorStyles.toolbarButton)
            && EditorUtility.DisplayDialog("Auto-Arrange", "Move every element to a default arrangement? (Undo works.)", "Arrange", "Cancel"))
            AutoArrange();
        if (GUILayout.Button(new GUIContent("Match Shop Panel", "Sets the layout's reference size to the shop panel's real size."), EditorStyles.toolbarButton))
            MatchPanel();
        if (GUILayout.Button("+ Section", EditorStyles.toolbarButton))
            AddSection("Section", Vector2.zero, new Vector2(600f, 400f));
        GUILayout.FlexibleSpace();
        if (_shop != null && _shop.layout != _layout && GUILayout.Button("Use In Shop", EditorStyles.toolbarButton))
        {
            Undo.RecordObject(_shop, "Assign Shop Layout");
            _shop.layout = _layout;
            EditorUtility.SetDirty(_shop);
        }
        else if (_shop != null && _shop.layout == _layout)
        {
            GUILayout.Label(_shop.useLayout ? "✓ Used by shop" : "Assigned, but Use Layout is off", EditorStyles.miniLabel);
        }
        EditorGUILayout.EndHorizontal();
    }

    private Vector2 ToGui(Vector2 layoutPos) => new Vector2(_view.center.x + layoutPos.x * _zoom, _view.center.y - layoutPos.y * _zoom);

    private Rect GuiRect(Vector2 center, Vector2 size)
    {
        var c = ToGui(center);
        var s = size * _zoom;
        return new Rect(c.x - s.x * 0.5f, c.y - s.y * 0.5f, s.x, s.y);
    }

    private void DrawCanvas(Rect area)
    {
        // Unity runs OnGUI twice per repaint. In the first (Layout) pass, GetRect hands back a placeholder
        // 1x1 rect, which would make the zoom zero or negative - and the grid's spacing loop below would then
        // never end, freezing the editor. Nothing is drawn in that pass anyway, so skip it, and skip any
        // window too small to draw into.
        if (Event.current.type == EventType.Layout || area.width < 40f || area.height < 40f) return;

        EditorGUI.DrawRect(area, new Color(0.13f, 0.13f, 0.13f));

        // Fit the panel's aspect ratio inside the area.
        var refSize = new Vector2(Mathf.Max(1f, _layout.referenceSize.x), Mathf.Max(1f, _layout.referenceSize.y));
        _zoom = Mathf.Max(0.0001f, Mathf.Min((area.width - 20f) / refSize.x, (area.height - 20f) / refSize.y));
        var viewSize = refSize * _zoom;
        _view = new Rect(area.center.x - viewSize.x * 0.5f, area.center.y - viewSize.y * 0.5f, viewSize.x, viewSize.y);

        DrawPanelBackground();
        DrawGrid();

        // Sections (back), then placements (front).
        for (int i = 0; i < _layout.sections.Count; i++)
            DrawSection(i);
        for (int i = 0; i < _layout.placements.Count; i++)
            DrawPlacement(i);

        HandleMouse(area);
    }

    private void DrawPanelBackground()
    {
        EditorGUI.DrawRect(_view, new Color(0.22f, 0.22f, 0.25f));
        Image bg = null;
        if (_shop != null)
        {
            var root = _shop.layoutRoot != null ? (Component)_shop.layoutRoot : _shop.panel;
            if (root != null) bg = root.GetComponent<Image>();
        }
        if (bg != null && bg.sprite != null && bg.sprite.texture != null)
        {
            var tex = bg.sprite.texture;
            var r = bg.sprite.textureRect;
            var uv = new Rect(r.x / tex.width, r.y / tex.height, r.width / tex.width, r.height / tex.height);
            var old = GUI.color;
            GUI.color = bg.color;
            GUI.DrawTextureWithTexCoords(_view, tex, uv);
            GUI.color = old;
        }
        Handles.color = new Color(1f, 1f, 1f, 0.6f);
        Handles.DrawSolidRectangleWithOutline(_view, Color.clear, new Color(1f, 1f, 1f, 0.6f));
    }

    private void DrawGrid()
    {
        float step = _grid * _zoom;
        if (!(step > 0f) || float.IsInfinity(step)) return; // also catches NaN
        while (step < 8f) step *= 2f; // keep lines readable when zoomed out (always ends: step > 0)
        var line = new Color(1f, 1f, 1f, 0.05f);
        for (float x = _view.center.x; x < _view.xMax; x += step) EditorGUI.DrawRect(new Rect(x, _view.y, 1f, _view.height), line);
        for (float x = _view.center.x - step; x > _view.x; x -= step) EditorGUI.DrawRect(new Rect(x, _view.y, 1f, _view.height), line);
        for (float y = _view.center.y; y < _view.yMax; y += step) EditorGUI.DrawRect(new Rect(_view.x, y, _view.width, 1f), line);
        for (float y = _view.center.y - step; y > _view.y; y -= step) EditorGUI.DrawRect(new Rect(_view.x, y, _view.width, 1f), line);
        var axis = new Color(1f, 1f, 1f, 0.15f);
        EditorGUI.DrawRect(new Rect(_view.center.x, _view.y, 1f, _view.height), axis);
        EditorGUI.DrawRect(new Rect(_view.x, _view.center.y, _view.width, 1f), axis);
    }

    private void DrawSection(int i)
    {
        var s = _layout.sections[i];
        var r = GuiRect(s.position, s.size);
        var fill = s.color;
        fill.a = Mathf.Max(0.12f, fill.a);
        bool selected = i == _selSection;
        Handles.DrawSolidRectangleWithOutline(r, fill, selected ? Color.yellow : new Color(1f, 1f, 1f, 0.35f));

        if (s.showTitle && !string.IsNullOrEmpty(s.title))
        {
            var style = new GUIStyle(EditorStyles.boldLabel) { alignment = TextAnchor.UpperCenter, fontSize = Mathf.Clamp(Mathf.RoundToInt(s.titleSize * _zoom), 8, 40) };
            style.normal.textColor = s.titleColor;
            GUI.Label(new Rect(r.x, r.y + 2f, r.width, r.height), s.title, style);
        }
        EditorGUI.DrawRect(HandleRect(r), selected ? Color.yellow : new Color(1f, 1f, 1f, 0.5f));
    }

    private static Rect HandleRect(Rect r) => new Rect(r.xMax - HandleSize, r.yMax - HandleSize, HandleSize, HandleSize);

    private Vector2 PlacementSize(ShopLayout.Placement p) => BaseSize(p.element) * Mathf.Max(0.01f, p.scale);

    private void DrawPlacement(int i)
    {
        var p = _layout.placements[i];
        if (p == null) return;
        var r = GuiRect(p.position, PlacementSize(p));
        bool exists = p.index < CountFor(p.element);
        bool afterSkips = p.element == ShopElement.Offer && p.index >= BaseOffers && exists;

        var color = ElementColor(p.element);
        float alpha = !p.controlled || !exists ? 0.15f : afterSkips ? 0.3f : 0.55f;
        bool selected = i == _selPlacement;
        Handles.DrawSolidRectangleWithOutline(r, new Color(color.r, color.g, color.b, alpha),
            selected ? Color.yellow : new Color(color.r, color.g, color.b, 0.95f));

        string label = ShopLayout.Label(p.element, p.index);
        if (!exists) label += "\n(not in shop)";
        else if (!p.controlled) label += "\n(not placed)";
        else if (afterSkips) label += "\n(after skips)";
        var style = new GUIStyle(EditorStyles.miniBoldLabel) { alignment = TextAnchor.MiddleCenter, wordWrap = true };
        style.normal.textColor = Color.white;
        GUI.Label(r, label, style);
    }

    // ---------- Mouse / keyboard ----------

    private Vector2 Snap(Vector2 v) => _snap ? new Vector2(Mathf.Round(v.x / _grid) * _grid, Mathf.Round(v.y / _grid) * _grid) : v;

    private void HandleMouse(Rect area)
    {
        var e = Event.current;
        if (e.type == EventType.MouseDown && e.button == 0 && area.Contains(e.mousePosition))
        {
            _drag = DragMode.None;
            // Placements are drawn on top, so they win the click.
            for (int i = _layout.placements.Count - 1; i >= 0; i--)
            {
                var p = _layout.placements[i];
                if (p == null || !GuiRect(p.position, PlacementSize(p)).Contains(e.mousePosition)) continue;
                Select(i, -1);
                BeginDrag(DragMode.Move, e.mousePosition, p.position, Vector2.zero);
                e.Use();
                return;
            }
            for (int i = _layout.sections.Count - 1; i >= 0; i--)
            {
                var s = _layout.sections[i];
                var r = GuiRect(s.position, s.size);
                if (HandleRect(r).Contains(e.mousePosition))
                {
                    Select(-1, i);
                    BeginDrag(DragMode.Resize, e.mousePosition, s.position, s.size);
                    e.Use();
                    return;
                }
                if (r.Contains(e.mousePosition))
                {
                    Select(-1, i);
                    BeginDrag(DragMode.Move, e.mousePosition, s.position, s.size);
                    e.Use();
                    return;
                }
            }
            Select(-1, -1);
            e.Use();
        }
        else if (e.type == EventType.MouseDrag && _drag != DragMode.None)
        {
            Undo.RecordObject(_layout, _drag == DragMode.Resize ? "Resize Shop Section" : "Move Shop Element");
            var d = (e.mousePosition - _dragMouseStart) / _zoom;
            d.y = -d.y; // GUI y goes down, layout y goes up

            if (_selPlacement >= 0)
            {
                _layout.placements[_selPlacement].position = Snap(_dragPosStart + d);
            }
            else if (_selSection >= 0)
            {
                var s = _layout.sections[_selSection];
                if (_drag == DragMode.Move)
                {
                    s.position = Snap(_dragPosStart + d);
                }
                else
                {
                    // Keep the top-left corner fixed and move the bottom-right one.
                    var topLeft = _dragPosStart + new Vector2(-_dragSizeStart.x, _dragSizeStart.y) * 0.5f;
                    var size = Snap(new Vector2(_dragSizeStart.x + d.x, _dragSizeStart.y - d.y));
                    size = Vector2.Max(size, new Vector2(40f, 40f));
                    s.size = size;
                    s.position = topLeft + new Vector2(size.x, -size.y) * 0.5f;
                }
            }
            EditorUtility.SetDirty(_layout);
            e.Use();
            Repaint();
        }
        else if (e.type == EventType.MouseUp && _drag != DragMode.None)
        {
            _drag = DragMode.None;
            e.Use();
        }

        if (_drag != DragMode.None) EditorGUIUtility.AddCursorRect(area, MouseCursor.MoveArrow);
    }

    private void BeginDrag(DragMode mode, Vector2 mouse, Vector2 pos, Vector2 size)
    {
        Undo.RecordObject(_layout, mode == DragMode.Resize ? "Resize Shop Section" : "Move Shop Element");
        _drag = mode;
        _dragMouseStart = mouse;
        _dragPosStart = pos;
        _dragSizeStart = size;
    }

    private void Select(int placement, int section)
    {
        _selPlacement = placement;
        _selSection = section;
        GUI.FocusControl(null);
        Repaint();
    }

    private void HandleKeys()
    {
        var e = Event.current;
        if (e.type != EventType.KeyDown || EditorGUIUtility.editingTextField) return;

        Vector2 nudge = Vector2.zero;
        float step = e.shift ? _grid : 1f;
        if (e.keyCode == KeyCode.LeftArrow) nudge.x = -step;
        if (e.keyCode == KeyCode.RightArrow) nudge.x = step;
        if (e.keyCode == KeyCode.UpArrow) nudge.y = step;
        if (e.keyCode == KeyCode.DownArrow) nudge.y = -step;

        if (nudge != Vector2.zero && (_selPlacement >= 0 || _selSection >= 0))
        {
            Undo.RecordObject(_layout, "Nudge Shop Element");
            if (_selPlacement >= 0) _layout.placements[_selPlacement].position += nudge;
            else _layout.sections[_selSection].position += nudge;
            EditorUtility.SetDirty(_layout);
            e.Use();
            Repaint();
        }
        else if ((e.keyCode == KeyCode.Delete || e.keyCode == KeyCode.Backspace) && _selSection >= 0)
        {
            Undo.RecordObject(_layout, "Delete Shop Section");
            _layout.sections.RemoveAt(_selSection);
            _selSection = -1;
            EditorUtility.SetDirty(_layout);
            e.Use();
            Repaint();
        }
    }

    // ---------- Sidebar ----------

    private void DrawSidebar()
    {
        EditorGUILayout.BeginVertical(GUILayout.Width(SidebarWidth));
        _sideScroll = EditorGUILayout.BeginScrollView(_sideScroll);

        EditorGUI.BeginChangeCheck();
        var refSize = EditorGUILayout.Vector2Field("Reference Size", _layout.referenceSize);
        if (EditorGUI.EndChangeCheck())
        {
            Undo.RecordObject(_layout, "Change Reference Size");
            _layout.referenceSize = Vector2.Max(refSize, Vector2.one);
            EditorUtility.SetDirty(_layout);
        }

        EditorGUILayout.Space();
        if (_selPlacement >= 0 && _selPlacement < _layout.placements.Count) DrawPlacementInspector(_layout.placements[_selPlacement]);
        else if (_selSection >= 0 && _selSection < _layout.sections.Count) DrawSectionInspector(_layout.sections[_selSection]);
        else EditorGUILayout.HelpBox("Click a box to select it. Drag to move; drag a section's corner to resize. " +
                                     "Arrow keys nudge (Shift = grid step).", MessageType.None);

        EditorGUILayout.Space();
        EditorGUILayout.LabelField("Elements", EditorStyles.boldLabel);
        for (int i = 0; i < _layout.placements.Count; i++)
        {
            var p = _layout.placements[i];
            if (p == null) continue;
            EditorGUILayout.BeginHorizontal();
            EditorGUI.BeginChangeCheck();
            bool controlled = EditorGUILayout.Toggle(p.controlled, GUILayout.Width(16));
            if (EditorGUI.EndChangeCheck())
            {
                Undo.RecordObject(_layout, "Toggle Shop Element");
                p.controlled = controlled;
                EditorUtility.SetDirty(_layout);
            }
            string label = ShopLayout.Label(p.element, p.index) + (p.index < CountFor(p.element) ? "" : "  (unused)");
            if (GUILayout.Toggle(i == _selPlacement, label, "Button")) { if (i != _selPlacement) Select(i, -1); }
            EditorGUILayout.EndHorizontal();
        }

        EditorGUILayout.Space();
        EditorGUILayout.LabelField("Sections", EditorStyles.boldLabel);
        for (int i = 0; i < _layout.sections.Count; i++)
            if (GUILayout.Toggle(i == _selSection, _layout.sections[i].title, "Button") && i != _selSection) Select(-1, i);

        EditorGUILayout.EndScrollView();
        EditorGUILayout.EndVertical();
    }

    private void DrawPlacementInspector(ShopLayout.Placement p)
    {
        EditorGUILayout.LabelField(ShopLayout.Label(p.element, p.index), EditorStyles.boldLabel);
        EditorGUI.BeginChangeCheck();
        bool controlled = EditorGUILayout.Toggle(new GUIContent("Placed By Layout", "Off = the shop leaves this where the scene puts it."), p.controlled);
        var pos = EditorGUILayout.Vector2Field("Position", p.position);
        float scale = EditorGUILayout.FloatField("Scale", p.scale);
        if (EditorGUI.EndChangeCheck())
        {
            Undo.RecordObject(_layout, "Edit Shop Element");
            p.controlled = controlled;
            p.position = pos;
            p.scale = Mathf.Max(0.05f, scale);
            EditorUtility.SetDirty(_layout);
        }
        if (p.element == ShopElement.Offer && p.index >= BaseOffers)
            EditorGUILayout.HelpBox("Only shows up once the player has skipped enough shops to unlock this slot.", MessageType.None);
        if (p.index >= CountFor(p.element))
            EditorGUILayout.HelpBox("The shop doesn't have this slot right now (check Shop Manager / always-sell slots).", MessageType.Warning);
        if (GUILayout.Button("Remove From Layout"))
        {
            Undo.RecordObject(_layout, "Remove Shop Element");
            _layout.placements.Remove(p);
            _selPlacement = -1;
            EditorUtility.SetDirty(_layout);
        }
    }

    private void DrawSectionInspector(ShopLayout.Section s)
    {
        EditorGUILayout.LabelField("Section", EditorStyles.boldLabel);
        EditorGUI.BeginChangeCheck();
        string title = EditorGUILayout.TextField("Title", s.title);
        bool showTitle = EditorGUILayout.Toggle("Show Title", s.showTitle);
        float titleSize = EditorGUILayout.FloatField("Title Size", s.titleSize);
        Color titleColor = EditorGUILayout.ColorField("Title Color", s.titleColor);
        Color color = EditorGUILayout.ColorField("Box Color", s.color);
        var pos = EditorGUILayout.Vector2Field("Position", s.position);
        var size = EditorGUILayout.Vector2Field("Size", s.size);
        if (EditorGUI.EndChangeCheck())
        {
            Undo.RecordObject(_layout, "Edit Shop Section");
            s.title = title;
            s.showTitle = showTitle;
            s.titleSize = Mathf.Max(1f, titleSize);
            s.titleColor = titleColor;
            s.color = color;
            s.position = pos;
            s.size = Vector2.Max(size, new Vector2(10f, 10f));
            EditorUtility.SetDirty(_layout);
        }
        if (GUILayout.Button("Delete Section"))
        {
            Undo.RecordObject(_layout, "Delete Shop Section");
            _layout.sections.Remove(s);
            _selSection = -1;
            EditorUtility.SetDirty(_layout);
        }
    }

    // ---------- Actions ----------

    private void CreateLayout()
    {
        if (!AssetDatabase.IsValidFolder("Assets/Soda")) AssetDatabase.CreateFolder("Assets", "Soda");
        var layout = CreateInstance<ShopLayout>();
        AssetDatabase.CreateAsset(layout, AssetDatabase.GenerateUniqueAssetPath(DefaultLayoutPath));
        _layout = layout;
        MatchPanel(quiet: true);
        AutoArrange();
        AssetDatabase.SaveAssets();
        if (_shop != null && _shop.layout == null)
        {
            Undo.RecordObject(_shop, "Assign Shop Layout");
            _shop.layout = layout;
            EditorUtility.SetDirty(_shop);
        }
        EditorGUIUtility.PingObject(layout);
    }

    private IEnumerable<(ShopElement el, int index)> AllSlots()
    {
        foreach (ShopElement el in System.Enum.GetValues(typeof(ShopElement)))
        {
            int count = ShopLayout.IsIndexed(el) ? CountFor(el) : 1;
            for (int i = 0; i < count; i++) yield return (el, i);
        }
    }

    private void AddMissing()
    {
        Undo.RecordObject(_layout, "Add Missing Shop Slots");
        var defaults = ArrangedPositions(out _, out _);
        int added = 0;
        foreach (var (el, i) in AllSlots())
        {
            if (_layout.Find(el, i) != null) continue;
            defaults.TryGetValue((el, i), out var pos);
            _layout.placements.Add(new ShopLayout.Placement { element = el, index = i, position = pos.Item1, scale = pos.Item2 <= 0f ? 1f : pos.Item2 });
            added++;
        }
        EditorUtility.SetDirty(_layout);
        ShowNotification(new GUIContent(added > 0 ? $"Added {added} slot(s)" : "Nothing missing"));
    }

    private void AutoArrange()
    {
        Undo.RecordObject(_layout, "Auto-Arrange Shop");
        var positions = ArrangedPositions(out var cardsBox, out var packsBox);
        foreach (var (el, i) in AllSlots())
        {
            var p = _layout.Find(el, i);
            if (p == null)
            {
                p = new ShopLayout.Placement { element = el, index = i };
                _layout.placements.Add(p);
            }
            var (pos, scale) = positions[(el, i)];
            p.position = pos;
            p.scale = scale;
            p.controlled = true;
        }

        _layout.sections.Clear();
        if (cardsBox.width > 0f) AddSection("Additives", cardsBox.center, cardsBox.size, record: false);
        if (packsBox.width > 0f) AddSection("Packs", packsBox.center, packsBox.size, record: false);
        EditorUtility.SetDirty(_layout);

        if (_arrangeOverflow > 1f)
            ShowNotification(new GUIContent($"Cards kept full size - the layout runs {_arrangeOverflow:0} past the bottom.\n" +
                                            "Lower Offer Card Scale, or drag things up."));
    }

    /// <summary>
    /// The default arrangement: coins top-center, card rows (offers then always-sell) under it at full size -
    /// as many per row as fit the panel's width, wrapping onto more rows - packs in a row below, buttons and
    /// info texts stacked bottom-right.
    /// Also returns the boxes for the two default sections (layout units, center origin, y up).
    /// </summary>
    private Dictionary<(ShopElement, int), (Vector2, float)> ArrangedPositions(out Rect cardsBox, out Rect packsBox)
    {
        var result = new Dictionary<(ShopElement, int), (Vector2, float)>();
        float w = _layout.referenceSize.x, h = _layout.referenceSize.y;
        const float gap = 30f, sectionPad = 30f, titleRoom = 60f;

        float top = h * 0.5f;
        result[(ShopElement.CoinsText, 0)] = (new Vector2(0f, top - 60f), 1f);

        // Cards.
        var cards = new List<(ShopElement, int)>();
        for (int i = 0; i < MaxOffers; i++) cards.Add((ShopElement.Offer, i));
        for (int i = 0; i < AlwaysSellCount; i++) cards.Add((ShopElement.AlwaysSell, i));
        Vector2 card = BaseSize(ShopElement.Offer);
        Vector2 pack = BaseSize(ShopElement.Pack);
        bool hasPacks = PackSlots > 0;

        float rightColumn = 320f; // room for the buttons on the right (they sit at the bottom, under the cards)

        // Cards always keep their full size (Offer Card Scale): as many as fit across the panel go in each
        // row, and the rest wrap onto new rows. Nothing is shrunk - if it all doesn't fit, it runs past the
        // bottom and the editor says so.
        const float cardScale = 1f;
        float usableW = w - 2f * (sectionPad + 24f);
        int perRow = Mathf.Max(1, Mathf.Min(cards.Count, Mathf.FloorToInt((usableW + gap) / (card.x + gap))));
        int rows = Mathf.Max(1, Mathf.CeilToInt(cards.Count / (float)perRow));

        Vector2 cs = card * cardScale;
        float rowH = cs.y + 50f; // + room for the price tag
        float cardsTop = top - 120f - titleRoom;
        float centerX = 0f; // cards use the full width
        for (int k = 0; k < cards.Count; k++)
        {
            int row = k / perRow, col = k % perRow;
            int inRow = Mathf.Min(perRow, cards.Count - row * perRow);
            float rowWidth = inRow * cs.x + (inRow - 1) * gap;
            float x = centerX - rowWidth * 0.5f + cs.x * 0.5f + col * (cs.x + gap);
            float y = cardsTop - cs.y * 0.5f - row * rowH;
            result[cards[k]] = (new Vector2(x, y), cardScale);
        }
        float widest = Mathf.Min(perRow, cards.Count) * cs.x + (Mathf.Min(perRow, cards.Count) - 1) * gap;
        float cardsBottom = cardsTop - rows * rowH + 50f;
        cardsBox = Rect.MinMaxRect(centerX - widest * 0.5f - sectionPad, cardsBottom - sectionPad - 20f,
                                   centerX + widest * 0.5f + sectionPad, cardsTop + titleRoom);

        // Packs.
        packsBox = new Rect();
        if (hasPacks)
        {
            float packsTop = cardsBox.yMin - 40f - titleRoom;
            float rowWidth = PackSlots * pack.x + (PackSlots - 1) * gap;
            float packsX = -rightColumn * 0.5f; // left of the button column
            for (int i = 0; i < PackSlots; i++)
            {
                float x = packsX - rowWidth * 0.5f + pack.x * 0.5f + i * (pack.x + gap);
                result[(ShopElement.Pack, i)] = (new Vector2(x, packsTop - pack.y * 0.5f), 1f);
            }
            packsBox = Rect.MinMaxRect(packsX - rowWidth * 0.5f - sectionPad, packsTop - pack.y - 50f - sectionPad,
                                       packsX + rowWidth * 0.5f + sectionPad, packsTop + titleRoom);
        }

        float lowest = hasPacks ? packsBox.yMin : cardsBox.yMin;
        _arrangeOverflow = Mathf.Max(0f, -h * 0.5f - lowest);

        // Buttons / texts, bottom-right column.
        float bx = w * 0.5f - rightColumn * 0.5f - 20f;
        float by = -h * 0.5f + 60f;
        result[(ShopElement.ContinueButton, 0)] = (new Vector2(bx, by), 1f);
        result[(ShopElement.RerollButton, 0)] = (new Vector2(bx, by + 84f), 1f);
        result[(ShopElement.NextRequirementText, 0)] = (new Vector2(bx, by + 160f), 1f);
        result[(ShopElement.SkipInfoText, 0)] = (new Vector2(bx, by + 215f), 1f);
        return result;
    }

    private void AddSection(string title, Vector2 center, Vector2 size, bool record = true)
    {
        if (record) Undo.RecordObject(_layout, "Add Shop Section");
        _layout.sections.Add(new ShopLayout.Section { title = title, position = center, size = size });
        _selSection = _layout.sections.Count - 1;
        _selPlacement = -1;
        EditorUtility.SetDirty(_layout);
    }

    private void MatchPanel(bool quiet = false)
    {
        RectTransform root = null;
        if (_shop != null) root = _shop.layoutRoot != null ? _shop.layoutRoot : (_shop.panel != null ? (RectTransform)_shop.panel.transform : null);
        if (root == null || root.rect.width < 1f || root.rect.height < 1f)
        {
            if (!quiet) ShowNotification(new GUIContent("No shop panel size found - kept the current size"));
            return;
        }
        Undo.RecordObject(_layout, "Match Shop Panel Size");
        _layout.referenceSize = root.rect.size;
        EditorUtility.SetDirty(_layout);
        if (!quiet) ShowNotification(new GUIContent($"Reference size: {root.rect.width:0} x {root.rect.height:0}"));
    }
}
#endif