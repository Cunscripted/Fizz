using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

/// <summary>
/// A pack for sale in the shop's pack section. Click to buy.
///
/// Make your own prefab with this component and assign it to ShopMenuController's Pack Card Prefab
/// for custom art - any of the fields below left empty are simply skipped. With no prefab at all,
/// ShopMenuController builds a basic one at runtime via CreateDefault().
/// </summary>
public class PackCard : MonoBehaviour, IPointerClickHandler, IPointerEnterHandler, IPointerExitHandler
{
    [Tooltip("Tinted with the pack's Tint color.")]
    public Image background;
    public Image iconImage;
    public TMP_Text nameText;
    [Tooltip("e.g. \"3 cards\" or \"Pick 1 of 3\".")]
    public TMP_Text contentsText;
    public TMP_Text descriptionText;
    [Tooltip("Optional - gets the pack's Rarity.")]
    public RarityShineController rarityShine;
    [Tooltip("Scale while hovered, relative to the scale the shop gave it.")]
    public float hoverScale = 1.06f;
    [Tooltip("Seconds of hovering before the pack's detail panel opens.")]
    public float hoverDelay = 0.35f;
    [Tooltip("Shows this pack's details on hover. Filled in automatically from ShopMenuController > Shop Pack Detail Panel.")]
    public PackDetailPanel detailPanel;

    public AdditivePack Pack { get; private set; }

    public event System.Action<PackCard> OnClicked;

    public RectTransform Rect => (RectTransform)transform;

    private Vector3 _baseScale = Vector3.one;
    private bool _hovered;
    private Coroutine _detailRoutine;
    private bool _detailShown;

    public void Setup(AdditivePack pack, float scale)
    {
        Pack = pack;
        _baseScale = Vector3.one * scale;
        Rect.localScale = _baseScale;
        if (pack == null) return;

        if (background != null) background.color = pack.tint;
        if (iconImage != null)
        {
            iconImage.enabled = pack.icon != null;
            if (pack.icon != null) iconImage.sprite = pack.icon;
        }
        if (nameText != null) nameText.text = pack.DisplayName;
        if (contentsText != null) contentsText.text = pack.ContentsSummary;
        if (descriptionText != null)
        {
            descriptionText.text = pack.description;
            descriptionText.gameObject.SetActive(!string.IsNullOrEmpty(pack.description));
        }
        rarityShine?.Apply(pack.rarity);
    }

    public void OnPointerClick(PointerEventData eventData) => OnClicked?.Invoke(this);

    public void OnPointerEnter(PointerEventData eventData)
    {
        _hovered = true;
        Rect.localScale = _baseScale * hoverScale;
        if (detailPanel != null && Pack != null)
        {
            if (_detailRoutine != null) StopCoroutine(_detailRoutine);
            _detailRoutine = StartCoroutine(ShowDetailAfterDelay());
        }
    }

    public void OnPointerExit(PointerEventData eventData)
    {
        HideDetail();
        if (!_hovered) return;
        _hovered = false;
        Rect.localScale = _baseScale;
    }

    // Bought (destroyed) or hidden while hovered - close the detail panel too.
    private void OnDisable() => HideDetail();

    private System.Collections.IEnumerator ShowDetailAfterDelay()
    {
        yield return new WaitForSeconds(hoverDelay);
        _detailRoutine = null;
        if (detailPanel == null || Pack == null) yield break;
        detailPanel.Show(Pack, this);
        _detailShown = true;
    }

    private void HideDetail()
    {
        if (_detailRoutine != null)
        {
            StopCoroutine(_detailRoutine);
            _detailRoutine = null;
        }
        if (_detailShown)
        {
            _detailShown = false;
            if (detailPanel != null) detailPanel.Hide(this);
        }
    }

    /// <summary>Builds a plain pack card (colored box, icon, name, contents, description) under parent.</summary>
    public static PackCard CreateDefault(Transform parent, Vector2 size)
    {
        var bg = ShopUI.CreateImage("PackCard (auto)", parent, Color.gray, true);
        var rect = bg.rectTransform;
        rect.sizeDelta = size;
        var card = bg.gameObject.AddComponent<PackCard>();
        card.background = bg;

        var icon = ShopUI.CreateImage("Icon", rect, Color.white);
        icon.preserveAspect = true;
        var iconRect = icon.rectTransform;
        iconRect.anchorMin = new Vector2(0.1f, 0.42f);
        iconRect.anchorMax = new Vector2(0.9f, 0.95f);
        iconRect.offsetMin = iconRect.offsetMax = Vector2.zero;
        card.iconImage = icon;

        var nameText = ShopUI.CreateText("Name", rect, "", 30f);
        nameText.fontStyle = FontStyles.Bold;
        nameText.enableAutoSizing = true;
        nameText.fontSizeMin = 14f;
        nameText.fontSizeMax = 30f;
        SetBand(nameText.rectTransform, 0.28f, 0.42f);
        card.nameText = nameText;

        var contents = ShopUI.CreateText("Contents", rect, "", 24f);
        SetBand(contents.rectTransform, 0.18f, 0.28f);
        card.contentsText = contents;

        var desc = ShopUI.CreateText("Description", rect, "", 18f);
        desc.enableAutoSizing = true;
        desc.fontSizeMin = 10f;
        desc.fontSizeMax = 18f;
        desc.color = new Color(1f, 1f, 1f, 0.85f);
        SetBand(desc.rectTransform, 0.02f, 0.18f);
        card.descriptionText = desc;

        return card;
    }

    private static void SetBand(RectTransform rect, float yMin, float yMax)
    {
        rect.anchorMin = new Vector2(0.05f, yMin);
        rect.anchorMax = new Vector2(0.95f, yMax);
        rect.offsetMin = rect.offsetMax = Vector2.zero;
    }
}