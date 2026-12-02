using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Full-screen reveal shown over the shop after a pack is bought. Shows every card in the pack (hover for
/// details, same as the shop). Keep All packs: one button adds them all. Choose Some packs: click cards to
/// select the ones to keep, then confirm.
///
/// Built entirely at runtime by ShopMenuController (Open()), and destroyed again when the player confirms.
/// </summary>
public class PackOpenOverlay : MonoBehaviour
{
    private const float SelectedScaleBoost = 1.12f;

    private AdditivePack _pack;
    private Action<List<AdditiveData>> _onDone;
    private readonly List<AdditiveData> _contents = new List<AdditiveData>();
    private readonly List<AdditiveCard> _cards = new List<AdditiveCard>();
    private readonly List<AdditiveCard> _selected = new List<AdditiveCard>();
    private readonly Dictionary<AdditiveCard, GameObject> _keepBadges = new Dictionary<AdditiveCard, GameObject>();
    private float _cardScale = 1f;
    private int _keepCount;
    private TMP_Text _title;
    private Button _confirm;
    private TMP_Text _confirmLabel;
    private AdditiveDetailPanel _detailPanel; // which panel shows these cards' details (null = the default one)

    /// <summary>
    /// Opens the reveal over `parent` (stretched to fill it). onDone gets the cards the player kept
    /// (possibly empty if they chose to take none).
    /// </summary>
    public static PackOpenOverlay Open(RectTransform parent, AdditivePack pack, List<AdditiveData> cards,
                                       AdditiveCard cardPrefab, float cardScale, Action<List<AdditiveData>> onDone,
                                       AdditiveDetailPanel detailPanel = null)
    {
        var dim = ShopUI.CreateImage("PackOpenOverlay (auto)", parent, new Color(0f, 0f, 0f, 0.8f), true);
        ShopUI.Stretch(dim.rectTransform);
        dim.rectTransform.SetAsLastSibling();

        var overlay = dim.gameObject.AddComponent<PackOpenOverlay>();
        overlay._detailPanel = detailPanel;
        overlay.Build(pack, cards ?? new List<AdditiveData>(), cardPrefab, cardScale, onDone);
        return overlay;
    }

    private void Build(AdditivePack pack, List<AdditiveData> cards, AdditiveCard cardPrefab, float cardScale,
                       Action<List<AdditiveData>> onDone)
    {
        _pack = pack;
        _onDone = onDone;
        _cardScale = Mathf.Max(0.1f, cardScale);
        foreach (var c in cards) if (c != null) _contents.Add(c);
        bool choose = pack != null && pack.pickMode == PackPickMode.ChooseSome;
        _keepCount = choose ? Mathf.Clamp(pack.chooseCount, 1, Mathf.Max(1, _contents.Count)) : _contents.Count;

        var root = (RectTransform)transform;

        _title = ShopUI.CreateText("Title", root, "", 48f);
        _title.fontStyle = FontStyles.Bold;
        var titleRect = _title.rectTransform;
        titleRect.anchorMin = new Vector2(0f, 0.8f);
        titleRect.anchorMax = new Vector2(1f, 0.95f);
        titleRect.offsetMin = titleRect.offsetMax = Vector2.zero;

        // Card row. Layout groups size by UNSCALED card width, so add the scale's extra width to the spacing.
        var row = ShopUI.CreateRect("Cards", root);
        row.anchorMin = new Vector2(0f, 0.25f);
        row.anchorMax = new Vector2(1f, 0.8f);
        row.offsetMin = row.offsetMax = Vector2.zero;
        var layout = row.gameObject.AddComponent<HorizontalLayoutGroup>();
        layout.childAlignment = TextAnchor.MiddleCenter;
        layout.childControlWidth = layout.childControlHeight = false;
        layout.childForceExpandWidth = layout.childForceExpandHeight = false;
        float cardWidth = cardPrefab != null ? ((RectTransform)cardPrefab.transform).sizeDelta.x : 200f;
        layout.spacing = 30f + cardWidth * (_cardScale * (choose ? SelectedScaleBoost : 1f) - 1f);

        if (cardPrefab != null)
        {
            foreach (var data in _contents)
            {
                var card = Instantiate(cardPrefab, row);
                card.draggable = false;
                card.detailPanel = _detailPanel;
                card.instance = new AdditiveInstance(data);
                card.Rect.localScale = Vector3.one * _cardScale;
                if (choose) card.OnCardClicked += ToggleSelected;
                _cards.Add(card);
            }
        }
        else
        {
            Debug.LogWarning("[PackOpenOverlay] No card prefab - the pack's cards can't be shown, but they're still added.", this);
        }

        // Buttons.
        _confirm = ShopUI.CreateButton("Confirm", root, "", new Vector2(320f, 72f));
        var confirmRect = (RectTransform)_confirm.transform;
        confirmRect.anchorMin = confirmRect.anchorMax = new Vector2(0.5f, 0.12f);
        confirmRect.anchoredPosition = choose ? new Vector2(-180f, 0f) : Vector2.zero;
        _confirmLabel = _confirm.GetComponentInChildren<TMP_Text>();
        _confirm.onClick.AddListener(Confirm);

        if (choose)
        {
            var none = ShopUI.CreateButton("TakeNone", root, "Take None", new Vector2(320f, 72f));
            var noneRect = (RectTransform)none.transform;
            noneRect.anchorMin = noneRect.anchorMax = new Vector2(0.5f, 0.12f);
            noneRect.anchoredPosition = new Vector2(180f, 0f);
            none.onClick.AddListener(() => Finish(new List<AdditiveData>()));
        }

        Refresh();
    }

    private void ToggleSelected(AdditiveCard card)
    {
        if (_selected.Remove(card))
        {
            SetSelectedVisual(card, false);
        }
        else
        {
            // At the limit: picking another swaps out the oldest pick, so a "pick 1" pack is just click-to-choose.
            if (_selected.Count >= _keepCount)
            {
                var oldest = _selected[0];
                _selected.RemoveAt(0);
                SetSelectedVisual(oldest, false);
            }
            _selected.Add(card);
            SetSelectedVisual(card, true);
        }
        Refresh();
    }

    private void SetSelectedVisual(AdditiveCard card, bool selected)
    {
        card.Rect.localScale = Vector3.one * _cardScale * (selected ? SelectedScaleBoost : 1f);

        if (!_keepBadges.TryGetValue(card, out var badge) || badge == null)
        {
            var text = ShopUI.CreateText("KeepBadge (auto)", card.Rect, "KEEP", 30f);
            text.fontStyle = FontStyles.Bold;
            text.color = new Color(0.45f, 1f, 0.5f);
            text.outlineWidth = 0.2f;
            text.outlineColor = new Color32(0, 0, 0, 255);
            var r = text.rectTransform;
            r.anchorMin = new Vector2(0f, 1f);
            r.anchorMax = new Vector2(1f, 1f);
            r.pivot = new Vector2(0.5f, 0f);
            r.sizeDelta = new Vector2(0f, 40f);
            r.anchoredPosition = new Vector2(0f, 4f);
            badge = text.gameObject;
            _keepBadges[card] = badge;
        }
        badge.SetActive(selected);
    }

    private void Refresh()
    {
        string packName = _pack != null ? _pack.DisplayName : "Pack";
        bool choose = _pack != null && _pack.pickMode == PackPickMode.ChooseSome;

        if (choose)
        {
            _title.text = $"{packName}: pick {_keepCount}  ({_selected.Count}/{_keepCount})";
            _confirm.interactable = _selected.Count == _keepCount || (_cards.Count > 0 && _selected.Count == _cards.Count);
            _confirmLabel.text = "Keep Selected";
        }
        else
        {
            _title.text = packName;
            _confirm.interactable = true;
            _confirmLabel.text = "Add to Deck";
        }
    }

    private void Confirm()
    {
        bool choose = _pack != null && _pack.pickMode == PackPickMode.ChooseSome;
        if (!choose)
        {
            Finish(new List<AdditiveData>(_contents)); // everything, even if no card could be shown
            return;
        }
        var kept = new List<AdditiveData>();
        foreach (var c in _selected)
            if (c != null && c.data != null) kept.Add(c.data);
        Finish(kept);
    }

    private void Finish(List<AdditiveData> kept)
    {
        var done = _onDone;
        _onDone = null;
        Destroy(gameObject);
        done?.Invoke(kept);
    }
}