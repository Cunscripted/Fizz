#if UNITY_EDITOR
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Draws an AdditivePack for the Packs tab of the Soda Editor window (Soda > Pack Editor) and for the
/// pack's own Inspector. Guaranteed cards are shown as tiles you can remove, drag additives onto, or
/// fill from the searchable list underneath.
/// </summary>
public static class PackEditorFields
{
    private const float TileWidth = 84f;
    private const float TileHeight = 104f;

    private static string _search = "";
    private static int _rarityFilter = -1; // -1 = any
    private static Vector2 _pickerScroll;
    private static List<AdditiveData> _sample;
    private static Object _sampleFor;

    public static void DrawPack(SerializedObject so)
    {
        var pack = (AdditivePack)so.targetObject;

        EditorGUILayout.LabelField("Identity", EditorStyles.boldLabel);
        EditorGUILayout.BeginHorizontal();
        EditorGUILayout.PropertyField(so.FindProperty("packName"));
        if (GUILayout.Button("Use Asset Name", GUILayout.Width(110)))
            so.FindProperty("packName").stringValue = so.targetObject.name;
        EditorGUILayout.EndHorizontal();
        EditorGUILayout.PropertyField(so.FindProperty("description"));
        var iconProp = so.FindProperty("icon");
        EditorGUILayout.PropertyField(iconProp);
        EditorGUILayout.PropertyField(so.FindProperty("tint"));
        EditorGUILayout.PropertyField(so.FindProperty("rarity"));
        DrawCardPreview(pack);

        EditorGUILayout.Space();
        EditorGUILayout.LabelField("Shop", EditorStyles.boldLabel);
        EditorGUILayout.PropertyField(so.FindProperty("price"));
        EditorGUILayout.PropertyField(so.FindProperty("shopWeight"));
        DrawShopPoolStatus(pack);

        EditorGUILayout.Space();
        EditorGUILayout.LabelField("Contents", EditorStyles.boldLabel);
        var modeProp = so.FindProperty("pickMode");
        EditorGUILayout.PropertyField(modeProp, new GUIContent("Player Gets"));
        if ((PackPickMode)modeProp.enumValueIndex == PackPickMode.ChooseSome)
            EditorGUILayout.PropertyField(so.FindProperty("chooseCount"), new GUIContent("Keeps How Many"));

        var guaranteed = so.FindProperty("guaranteed");
        EditorGUILayout.LabelField($"Guaranteed Cards ({CountNonNull(guaranteed)})", EditorStyles.miniBoldLabel);
        DrawTileGrid(guaranteed);

        EditorGUILayout.Space();
        EditorGUILayout.LabelField("Random Cards", EditorStyles.boldLabel);
        EditorGUILayout.PropertyField(so.FindProperty("randomCount"));
        var randomPool = so.FindProperty("randomPool");
        if (so.FindProperty("randomCount").intValue > 0)
        {
            EditorGUILayout.PropertyField(so.FindProperty("allowDuplicates"));
            EditorGUILayout.PropertyField(so.FindProperty("useShopRarityBoost"), new GUIContent("Use Shop Rarity Boost"));
            var custom = so.FindProperty("useCustomWeights");
            EditorGUILayout.PropertyField(custom);
            if (custom.boolValue)
            {
                EditorGUI.indentLevel++;
                EditorGUILayout.PropertyField(so.FindProperty("commonWeight"));
                EditorGUILayout.PropertyField(so.FindProperty("uncommonWeight"));
                EditorGUILayout.PropertyField(so.FindProperty("rareWeight"));
                EditorGUILayout.PropertyField(so.FindProperty("legendaryWeight"));
                EditorGUI.indentLevel--;
            }
            EditorGUILayout.HelpBox(randomPool.arraySize == 0
                ? "Random Pool is empty, so random cards come from the shop's whole additive pool."
                : "Random cards come from the Random Pool below.", MessageType.None);
            SodaEditorFields.DrawAdditivePool(randomPool);
            DrawOdds(so, pack);
        }

        EditorGUILayout.Space();
        DrawPicker(guaranteed, randomPool);

        EditorGUILayout.Space();
        DrawSummary(so, pack);
    }

    // ---------- Tiles ----------

    private static int CountNonNull(SerializedProperty list)
    {
        int n = 0;
        for (int i = 0; i < list.arraySize; i++)
            if (list.GetArrayElementAtIndex(i).objectReferenceValue != null) n++;
        return n;
    }

    /// <summary>The list as card tiles (✕ to remove, click to select the asset), with drag-and-drop to add.</summary>
    private static void DrawTileGrid(SerializedProperty list)
    {
        float width = Mathf.Max(TileWidth + 8f, EditorGUIUtility.currentViewWidth - 290f);
        int perRow = Mathf.Max(1, Mathf.FloorToInt(width / (TileWidth + 6f)));
        int rows = Mathf.Max(1, Mathf.CeilToInt(list.arraySize / (float)perRow));

        Rect area = GUILayoutUtility.GetRect(width, rows * (TileHeight + 6f) + 24f, GUILayout.ExpandWidth(true));
        GUI.Box(area, GUIContent.none);

        int removeAt = -1;
        for (int i = 0; i < list.arraySize; i++)
        {
            var data = list.GetArrayElementAtIndex(i).objectReferenceValue as AdditiveData;
            int row = i / perRow, col = i % perRow;
            var tile = new Rect(area.x + 4f + col * (TileWidth + 6f), area.y + 4f + row * (TileHeight + 6f), TileWidth, TileHeight);
            if (DrawTile(tile, data)) removeAt = i;
        }

        var hint = new Rect(area.x, area.yMax - 20f, area.width, 18f);
        GUI.Label(hint, list.arraySize == 0 ? "Drag additives here, or add them from the list below."
                                            : "Drag more additives here. Click a tile to find its asset.",
                  EditorStyles.centeredGreyMiniLabel);

        if (removeAt >= 0)
        {
            list.GetArrayElementAtIndex(removeAt).objectReferenceValue = null; // some Unity versions only clear on delete
            list.DeleteArrayElementAtIndex(removeAt);
        }

        HandleDrop(area, list);
    }

    /// <summary>Returns true if the tile's remove button was clicked.</summary>
    private static bool DrawTile(Rect tile, AdditiveData data)
    {
        GUI.Box(tile, GUIContent.none, EditorStyles.helpBox);

        var strip = new Rect(tile.x, tile.y, tile.width, 4f);
        EditorGUI.DrawRect(strip, data != null ? RarityColor(data.rarity) : Color.gray);

        var iconRect = new Rect(tile.x + 10f, tile.y + 8f, tile.width - 20f, tile.width - 20f);
        DrawSprite(iconRect, data != null ? data.icon : null);

        var nameRect = new Rect(tile.x + 2f, iconRect.yMax + 2f, tile.width - 4f, tile.yMax - iconRect.yMax - 4f);
        var style = new GUIStyle(EditorStyles.miniLabel) { alignment = TextAnchor.UpperCenter, wordWrap = true, clipping = TextClipping.Clip };
        GUI.Label(nameRect, data != null ? (string.IsNullOrEmpty(data.additiveName) ? data.name : data.additiveName) : "(empty)", style);

        if (data != null && Event.current.type == EventType.MouseDown && tile.Contains(Event.current.mousePosition)
            && !new Rect(tile.xMax - 18f, tile.y + 4f, 16f, 16f).Contains(Event.current.mousePosition))
        {
            EditorGUIUtility.PingObject(data);
            Event.current.Use();
        }

        return GUI.Button(new Rect(tile.xMax - 18f, tile.y + 4f, 16f, 16f), "✕", EditorStyles.miniButton);
    }

    private static void HandleDrop(Rect area, SerializedProperty list)
    {
        var e = Event.current;
        if (!area.Contains(e.mousePosition)) return;
        if (e.type != EventType.DragUpdated && e.type != EventType.DragPerform) return;

        var dropped = DragAndDrop.objectReferences.OfType<AdditiveData>().ToList();
        if (dropped.Count == 0) return;

        DragAndDrop.visualMode = DragAndDropVisualMode.Copy;
        if (e.type == EventType.DragPerform)
        {
            DragAndDrop.AcceptDrag();
            foreach (var d in dropped) Append(list, d);
        }
        e.Use();
    }

    private static void Append(SerializedProperty list, Object value)
    {
        int index = list.arraySize;
        list.arraySize++;
        list.GetArrayElementAtIndex(index).objectReferenceValue = value;
    }

    private static void DrawSprite(Rect rect, Sprite sprite)
    {
        if (sprite == null || sprite.texture == null)
        {
            GUI.Label(rect, "No Icon", EditorStyles.centeredGreyMiniLabel);
            return;
        }
        // Draw the sprite's own region of its texture (works for atlased/sliced sprites too), aspect-fit.
        var tex = sprite.texture;
        var r = sprite.textureRect;
        var uv = new Rect(r.x / tex.width, r.y / tex.height, r.width / tex.width, r.height / tex.height);
        float aspect = r.width / Mathf.Max(1f, r.height);
        var fit = rect;
        if (aspect >= 1f) { fit.height = rect.width / aspect; fit.y += (rect.height - fit.height) * 0.5f; }
        else { fit.width = rect.height * aspect; fit.x += (rect.width - fit.width) * 0.5f; }
        GUI.DrawTextureWithTexCoords(fit, tex, uv);
    }

    // ---------- Picker ----------

    /// <summary>Searchable list of every additive in the project, with buttons to add to either list.</summary>
    private static void DrawPicker(SerializedProperty guaranteed, SerializedProperty randomPool)
    {
        EditorGUILayout.LabelField("Add Additives", EditorStyles.boldLabel);
        EditorGUILayout.BeginHorizontal();
        _search = EditorGUILayout.TextField(_search, EditorStyles.toolbarSearchField);
        var rarityNames = new[] { "Any Rarity" }.Concat(System.Enum.GetNames(typeof(Rarity))).ToArray();
        _rarityFilter = EditorGUILayout.Popup(_rarityFilter + 1, rarityNames, GUILayout.Width(110)) - 1;
        EditorGUILayout.EndHorizontal();

        var ban = SodaEditorFields.FindBanList();
        var all = AssetDatabase.FindAssets("t:AdditiveData")
            .Select(g => AssetDatabase.LoadAssetAtPath<AdditiveData>(AssetDatabase.GUIDToAssetPath(g)))
            .Where(a => a != null)
            .Where(a => _rarityFilter < 0 || (int)a.rarity == _rarityFilter)
            .Where(a => string.IsNullOrEmpty(_search)
                        || a.name.IndexOf(_search, System.StringComparison.OrdinalIgnoreCase) >= 0
                        || (a.additiveName ?? "").IndexOf(_search, System.StringComparison.OrdinalIgnoreCase) >= 0)
            .OrderBy(a => a.rarity).ThenBy(a => a.name)
            .ToList();

        _pickerScroll = EditorGUILayout.BeginScrollView(_pickerScroll, "box", GUILayout.Height(200));
        foreach (var a in all)
        {
            EditorGUILayout.BeginHorizontal();
            var iconRect = GUILayoutUtility.GetRect(20f, 20f, GUILayout.Width(20f));
            DrawSprite(iconRect, a.icon);
            var color = GUI.color;
            GUI.color = RarityColor(a.rarity);
            GUILayout.Label("■", GUILayout.Width(12));
            GUI.color = color;
            string label = string.IsNullOrEmpty(a.additiveName) ? a.name : a.additiveName;
            if (ban != null && ban.IsBanned(a)) label += "  (banned)";
            GUILayout.Label(label);
            if (GUILayout.Button(new GUIContent("+ Guaranteed", "Add to this pack's guaranteed cards."), EditorStyles.miniButtonLeft, GUILayout.Width(90)))
                Append(guaranteed, a);
            if (GUILayout.Button(new GUIContent("+ Random Pool", "Add to the pool the random cards are rolled from."), EditorStyles.miniButtonRight, GUILayout.Width(95)))
                Append(randomPool, a);
            EditorGUILayout.EndHorizontal();
        }
        if (all.Count == 0) GUILayout.Label("No additives match.", EditorStyles.centeredGreyMiniLabel);
        EditorGUILayout.EndScrollView();
    }

    // ---------- Odds / summary ----------

    private static ShopManager FindShop() => Object.FindObjectOfType<ShopManager>();

    private static void DrawShopPoolStatus(AdditivePack pack)
    {
        var shop = FindShop();
        if (shop == null)
        {
            EditorGUILayout.HelpBox("No ShopManager in the open scene - open the gameplay scene to check whether this pack is in the shop.", MessageType.None);
            return;
        }
        if (shop.packPool.Contains(pack))
        {
            EditorGUILayout.HelpBox($"In the shop's pack pool ({shop.packOfferCount} pack slot(s) per visit).", MessageType.None);
            return;
        }
        EditorGUILayout.BeginHorizontal();
        EditorGUILayout.HelpBox("Not in the shop's pack pool yet - it won't show up in the shop.", MessageType.Warning);
        if (GUILayout.Button("Add to Shop", GUILayout.Width(100), GUILayout.Height(38)))
        {
            Undo.RecordObject(shop, "Add Pack to Shop");
            shop.packPool.Add(pack);
            EditorUtility.SetDirty(shop);
        }
        EditorGUILayout.EndHorizontal();
    }

    /// <summary>Chance of each rarity for ONE random card (before any shop boost).</summary>
    private static void DrawOdds(SerializedObject so, AdditivePack pack)
    {
        var shop = FindShop();
        List<AdditiveData> pool = pack.randomPool != null && pack.randomPool.Exists(a => a != null)
            ? pack.randomPool
            : shop != null ? shop.additivePool : null;
        if (pool == null || !pool.Exists(a => a != null))
        {
            EditorGUILayout.HelpBox("No pool to roll from yet (empty Random Pool, and no ShopManager in the open scene).", MessageType.Warning);
            return;
        }

        var weights = pack.useCustomWeights ? pack.CustomWeights
            : shop != null ? shop.BaseWeights
            : new RarityWeightedPicker.Weights { common = 100f, uncommon = 40f, rare = 12f, legendary = 3f };

        var byRarity = new float[4];
        float total = 0f;
        foreach (var a in pool)
        {
            if (a == null) continue;
            float w = RarityWeightedPicker.BaseWeight(a.rarity, weights);
            byRarity[(int)a.rarity] += w;
            total += w;
        }
        if (total <= 0f) return;

        var parts = new List<string>();
        for (int i = 0; i < 4; i++)
            if (byRarity[i] > 0f) parts.Add($"{(Rarity)i} {byRarity[i] / total:P0}");
        EditorGUILayout.HelpBox($"Each random card ({pool.Count(a => a != null)} in pool): " + string.Join(" · ", parts) +
                                (pack.useShopRarityBoost ? "\nRarer cards get more likely with the shop's boosts (fast wins, skips)." : ""),
                                MessageType.None);
    }

    private static void DrawSummary(SerializedObject so, AdditivePack pack)
    {
        EditorGUILayout.LabelField("Summary", EditorStyles.boldLabel);
        string keeps = pack.pickMode == PackPickMode.KeepAll ? "keeps all of them" : $"keeps {pack.KeepCount} of them";
        EditorGUILayout.HelpBox($"{pack.TotalCards} card(s): {pack.GuaranteedCount} guaranteed + {Mathf.Max(0, pack.randomCount)} random. " +
                                $"The player {keeps}. Costs {pack.price}. Shows on the card as \"{pack.ContentsSummary}\".",
                                pack.TotalCards == 0 ? MessageType.Warning : MessageType.Info);

        if (GUILayout.Button("Roll a Sample Pack"))
        {
            so.ApplyModifiedProperties();
            var shop = FindShop();
            _sample = shop != null ? shop.RollPack(pack, 1f)
                : pack.Roll(null, new RarityWeightedPicker.Weights { common = 100f, uncommon = 40f, rare = 12f, legendary = 3f }, 1f);
            _sampleFor = pack;
        }
        if (_sample != null && _sampleFor == pack)
        {
            string names = _sample.Count == 0 ? "(nothing - check the pools)"
                : string.Join(", ", _sample.Select(a => $"{(string.IsNullOrEmpty(a.additiveName) ? a.name : a.additiveName)} ({a.rarity})"));
            EditorGUILayout.HelpBox("Sample: " + names, MessageType.None);
        }
    }

    /// <summary>Rough look of the shop card: tint, icon, name, contents line.</summary>
    private static void DrawCardPreview(AdditivePack pack)
    {
        EditorGUILayout.BeginHorizontal();
        GUILayout.Label("Card Preview", GUILayout.Width(EditorGUIUtility.labelWidth));
        var rect = GUILayoutUtility.GetRect(110f, 150f, GUILayout.Width(110f));
        EditorGUI.DrawRect(rect, pack.tint);
        DrawSprite(new Rect(rect.x + 10f, rect.y + 8f, rect.width - 20f, 80f), pack.icon);
        var center = new GUIStyle(EditorStyles.boldLabel) { alignment = TextAnchor.MiddleCenter, wordWrap = true };
        center.normal.textColor = Color.white;
        GUI.Label(new Rect(rect.x + 2f, rect.y + 90f, rect.width - 4f, 30f), pack.DisplayName, center);
        var small = new GUIStyle(EditorStyles.miniLabel) { alignment = TextAnchor.MiddleCenter };
        small.normal.textColor = Color.white;
        GUI.Label(new Rect(rect.x, rect.y + 122f, rect.width, 18f), $"{pack.ContentsSummary} · {pack.price}", small);
        EditorGUILayout.EndHorizontal();
    }

    private static RarityPalette _palette;
    private static bool _paletteSearched;

    private static Color RarityColor(Rarity rarity)
    {
        if (!_paletteSearched)
        {
            _paletteSearched = true;
            var guid = AssetDatabase.FindAssets("t:RarityPalette").FirstOrDefault();
            if (guid != null) _palette = AssetDatabase.LoadAssetAtPath<RarityPalette>(AssetDatabase.GUIDToAssetPath(guid));
        }
        if (_palette != null) return _palette.GetColor(rarity);
        switch (rarity)
        {
            case Rarity.Uncommon: return new Color(0.3f, 0.8f, 0.4f);
            case Rarity.Rare: return new Color(0.3f, 0.55f, 1f);
            case Rarity.Legendary: return new Color(1f, 0.65f, 0.15f);
            default: return new Color(0.75f, 0.75f, 0.75f);
        }
    }
}

[CustomEditor(typeof(AdditivePack))]
public class AdditivePackEditor : Editor
{
    public override void OnInspectorGUI()
    {
        serializedObject.Update();
        PackEditorFields.DrawPack(serializedObject);
        serializedObject.ApplyModifiedProperties();
    }
}
#endif
