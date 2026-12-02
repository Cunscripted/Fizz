using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Small runtime UI builders shared by the shop, pack cards and the pack-opening overlay - the
/// "works with zero scene setup" fallbacks. For styled versions, build your own in the scene/prefab
/// and assign it to the matching field instead.
/// </summary>
public static class ShopUI
{
    public static RectTransform CreateRect(string name, Transform parent)
    {
        var go = new GameObject(name, typeof(RectTransform));
        var rect = (RectTransform)go.transform;
        rect.SetParent(parent, false);
        return rect;
    }

    public static void Stretch(RectTransform rect, float inset = 0f)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = new Vector2(inset, inset);
        rect.offsetMax = new Vector2(-inset, -inset);
    }

    public static Image CreateImage(string name, Transform parent, Color color, bool raycast = false)
    {
        var rect = CreateRect(name, parent);
        var image = rect.gameObject.AddComponent<Image>();
        image.color = color;
        image.raycastTarget = raycast;
        return image;
    }

    public static TMP_Text CreateText(string name, Transform parent, string text, float fontSize,
                                      TextAlignmentOptions alignment = TextAlignmentOptions.Center)
    {
        var rect = CreateRect(name, parent);
        var tmp = rect.gameObject.AddComponent<TextMeshProUGUI>();
        tmp.text = text;
        tmp.fontSize = fontSize;
        tmp.alignment = alignment;
        tmp.color = Color.white;
        tmp.raycastTarget = false;
        return tmp;
    }

    /// <summary>Dark box + auto-sized label, centered on its anchor.</summary>
    public static Button CreateButton(string name, Transform parent, string label, Vector2 size)
    {
        var image = CreateImage(name, parent, new Color(0.12f, 0.12f, 0.16f, 0.9f), true);
        var rect = image.rectTransform;
        rect.sizeDelta = size;
        var button = image.gameObject.AddComponent<Button>();
        button.targetGraphic = image;

        var text = CreateText("Label", rect, label, 32f);
        Stretch(text.rectTransform, 6f);
        text.enableAutoSizing = true;
        text.fontSizeMin = 12f;
        text.fontSizeMax = 32f;
        return button;
    }

    /// <summary>
    /// A price label hanging just under a card (child of the card, so it moves and scales with it).
    /// Reuses an existing one if the card already has it.
    /// </summary>
    public static TMP_Text AttachPriceTag(RectTransform card, float fontSize)
    {
        var existing = card.Find("PriceTag (auto)");
        if (existing != null) return existing.GetComponent<TMP_Text>();

        var text = CreateText("PriceTag (auto)", card, "", fontSize);
        var rect = text.rectTransform;
        rect.anchorMin = new Vector2(0f, 0f);
        rect.anchorMax = new Vector2(1f, 0f);
        rect.pivot = new Vector2(0.5f, 1f);
        rect.sizeDelta = new Vector2(0f, fontSize * 1.4f);
        rect.anchoredPosition = new Vector2(0f, -4f);
        text.fontStyle = FontStyles.Bold;
        text.outlineWidth = 0.2f;
        text.outlineColor = new Color32(0, 0, 0, 255);
        return text;
    }

    /// <summary>
    /// Shows an icon (e.g. a coin) just left of a text's actual words - follows the text as it gets longer or
    /// shorter, whatever its alignment. Call again after changing the text. icon = null hides it.
    /// The icon's height is fontSize * scale.
    /// </summary>
    public static void SetIconBeside(TMP_Text text, Sprite icon, float scale, float gap = 6f)
    {
        if (text == null) return;
        var existing = text.transform.Find("Icon (auto)");
        Image image = existing != null ? existing.GetComponent<Image>() : null;

        if (icon == null)
        {
            if (image != null) image.gameObject.SetActive(false);
            return;
        }

        if (image == null)
        {
            image = CreateImage("Icon (auto)", text.transform, Color.white);
            image.preserveAspect = true;
            image.rectTransform.anchorMin = image.rectTransform.anchorMax = new Vector2(0.5f, 0.5f);
            image.rectTransform.pivot = new Vector2(0.5f, 0.5f);
        }
        image.gameObject.SetActive(true);
        image.sprite = icon;

        float size = text.fontSize * Mathf.Max(0.1f, scale);
        float aspect = icon.rect.height > 0f ? icon.rect.width / icon.rect.height : 1f;
        image.rectTransform.sizeDelta = new Vector2(size * aspect, size);

        // textBounds = where the words actually are, in the text's own local space.
        text.ForceMeshUpdate();
        var bounds = text.textBounds;
        bool empty = string.IsNullOrEmpty(text.text) || bounds.size.x <= 0f;
        float left = empty ? 0f : bounds.min.x;
        float middle = empty ? 0f : bounds.center.y;
        image.rectTransform.localPosition = new Vector3(left - gap - size * aspect * 0.5f, middle, 0f);
    }

    /// <summary>
    /// Makes a UI object draw above everything else in its canvas (and other canvases with a lower Sorting Order),
    /// wherever it sits in the hierarchy, by giving it its own sorting canvas. That canvas has no raycaster, so the
    /// object also never blocks clicks or steals hover from what's underneath - right for display-only panels.
    /// Call it after the object is activated: Unity can drop Override Sorting set while it's inactive.
    /// </summary>
    public static void DrawOnTop(GameObject go, int sortingOrder)
    {
        if (go == null) return;
        var canvas = go.GetComponent<Canvas>();
        if (canvas == null) canvas = go.AddComponent<Canvas>();
        canvas.overrideSorting = true;
        canvas.sortingOrder = sortingOrder;
    }

    /// <summary>Dims a card (and stops it looking clickable) without touching its own visuals.</summary>
    public static void SetDimmed(GameObject go, bool dimmed, float dimAlpha)
    {
        var group = go.GetComponent<CanvasGroup>();
        if (group == null)
        {
            if (!dimmed) return;
            group = go.AddComponent<CanvasGroup>();
        }
        group.alpha = dimmed ? dimAlpha : 1f;
    }

    /// <summary>
    /// A "SOLD" stand-in that takes over a bought card's exact spot (same parent, sibling index,
    /// anchors, size and scale), so layout groups don't shuffle the remaining cards around.
    /// </summary>
    public static RectTransform CreateSoldPlaceholder(RectTransform replacing, string label)
    {
        var rect = CreateRect("Sold (auto)", replacing.parent);
        rect.SetSiblingIndex(replacing.GetSiblingIndex());
        rect.anchorMin = replacing.anchorMin;
        rect.anchorMax = replacing.anchorMax;
        rect.pivot = replacing.pivot;
        rect.sizeDelta = replacing.sizeDelta;
        rect.anchoredPosition = replacing.anchoredPosition;
        rect.localScale = replacing.localScale;

        var le = replacing.GetComponent<LayoutElement>();
        if (le != null)
        {
            var copy = rect.gameObject.AddComponent<LayoutElement>();
            copy.preferredWidth = le.preferredWidth;
            copy.preferredHeight = le.preferredHeight;
            copy.minWidth = le.minWidth;
            copy.minHeight = le.minHeight;
        }

        var bg = CreateImage("Background", rect, new Color(0f, 0f, 0f, 0.25f));
        Stretch(bg.rectTransform);
        var text = CreateText("Label", rect, label, 40f);
        Stretch(text.rectTransform);
        text.fontStyle = FontStyles.Bold;
        text.color = new Color(1f, 1f, 1f, 0.6f);
        return rect;
    }

    /// <summary>Centers rect on a point given in the root's local space (relative to the root's center).</summary>
    public static void PlaceInRoot(RectTransform rect, RectTransform root, Vector2 offsetFromCenter)
    {
        if (rect.parent == root)
        {
            rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
            rect.pivot = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = offsetFromCenter;
            return;
        }

        // Lives under some other parent (e.g. a Button already placed in the scene): move it in world space.
        rect.pivot = new Vector2(0.5f, 0.5f);
        rect.position = root.TransformPoint(root.rect.center + offsetFromCenter);
    }
}