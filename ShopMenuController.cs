using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// The between-rounds shop. Listens for RoundManager's shop offers and shows:
///   - the random offer cards (click to buy, each has a price tag; bought cards turn into "SOLD"),
///   - the always-sell slots (same, once per visit),
///   - a pack section (ShopManager.packPool / packOfferCount) - buying one opens PackOpenOverlay,
///   - the player's coins, Reroll, and Skip/Continue (leaving without buying anything is a skip).
///
/// Placement: if a ShopLayout is assigned (edit it with Soda > Shop Layout Editor), everything it has a
/// position for is placed there, plus its section boxes are drawn behind. Anything it doesn't cover
/// falls back to the old setup - offer cards in offerContainer's HorizontalLayoutGroup, packs in
/// packContainer (auto-created if empty), buttons where the scene has them.
///
/// panel.Show() is called BEFORE spawning cards, not after - Unity's layout system doesn't run its
/// automatic rebuild pass on objects that are inactive in the hierarchy, and LerpPanel deactivates its
/// GameObject while hidden. A forced rebuild after spawning covers it either way.
/// </summary>
public class ShopMenuController : MonoBehaviour
{
    public RoundManager roundManager;
    public LerpPanel panel;
    public AdditiveCard offerCardPrefab;
    [Tooltip("Holds offer cards that the Layout doesn't place. Should have a HorizontalLayoutGroup to space them.")]
    public RectTransform offerContainer;
    [Tooltip("Scale multiplier applied to offer cards so they stand out as the focus of the shop screen. " +
             "Note: HorizontalLayoutGroup allocates space based on each card's unscaled size, not this " +
             "multiplier - if cards look like they're overlapping with a high scale, increase the layout " +
             "group's Spacing to compensate.")]
    public float offerCardScale = 1.3f;

    [Header("Layout")]
    [Tooltip("Where everything goes - edit with Soda > Shop Layout Editor. Leave empty for the old layout-group setup.")]
    public ShopLayout layout;
    public bool useLayout = true;
    [Tooltip("What layout positions are measured from (its center). Empty = the shop panel itself.")]
    public RectTransform layoutRoot;
    [Tooltip("Where the layout's section boxes go in the panel's children. 0 = behind everything; raise it if " +
             "your panel has its own background child that would otherwise cover them.")]
    public int sectionSiblingIndex = 0;

    [Header("Coins")]
    [Tooltip("Optional picture for the currency. Shown just left of the coin count and every price tag. " +
             "When set, any $ in Coins Format / Price Format is left out, since the icon replaces it.")]
    public Sprite coinIcon;
    [Tooltip("Coin icon height, relative to the text's font size (1 = same height as the text).")]
    [Range(0.3f, 3f)] public float coinIconScale = 1f;
    [Tooltip("Space between the coin icon and the number.")]
    public float coinIconGap = 6f;
    [Tooltip("Shows the player's coins. If empty (and Auto Create is on), a basic one is made at the top of the shop.")]
    public TMP_Text coinsText;
    public bool autoCreateCoinsText = true;
    [Tooltip("{0} = coins.")]
    public string coinsFormat = "${0}";
    [Tooltip("Added after the coins while the round's earnings are fresh. {0} = total earned, {1} = for winning, " +
             "{2} = for leftover attempts, {3} = for big scores. Empty = don't show.")]
    public string earnedFormat = "  <size=60%>(+{0} this round)</size>";

    [Header("Prices")]
    [Tooltip("{0} = price.")]
    public string priceFormat = "${0}";
    public float priceTagFontSize = 34f;
    public Color affordableColor = new Color(1f, 0.88f, 0.35f);
    public Color tooExpensiveColor = new Color(1f, 0.4f, 0.4f);
    [Tooltip("Opacity of cards the player can't afford right now.")]
    [Range(0f, 1f)] public float tooExpensiveAlpha = 0.55f;
    public string soldLabel = "SOLD";

    [Header("Packs")]
    [Tooltip("Holds pack cards that the Layout doesn't place. Empty = one is made under the offer row.")]
    public RectTransform packContainer;
    [Tooltip("Optional prefab with a PackCard component, for your own pack art. Empty = a basic generated card.")]
    public PackCard packCardPrefab;
    [Tooltip("Size of the generated pack card (when no prefab is set).")]
    public Vector2 defaultPackCardSize = new Vector2(220f, 300f);
    public float packCardScale = 1f;
    [Tooltip("Scale of the cards shown when a pack is opened.")]
    public float packRevealCardScale = 1.1f;

    [Header("Detail Panels")]
    [Tooltip("Optional - a separate additive detail panel for cards in the shop (offers, always-sell slots, cards in " +
             "an opened pack). A second AdditiveDetailPanel object styled however you like. Empty = the normal panel.")]
    public AdditiveDetailPanel shopCardDetailPanel;
    [Tooltip("Optional - the panel that shows a pack's name, price and contents when its card is hovered. Empty = none.")]
    public PackDetailPanel shopPackDetailPanel;
    [Tooltip("Turn every other additive detail panel (your normal one) completely off while the shop is open, so only " +
             "the shop's own panels ever show here - even for cards outside the shop, like the deck view. " +
             "They turn back on when the shop closes.")]
    public bool disableNormalPanelInShop = true;

    [Header("Other Panels")]
    [Tooltip("Optional - closed automatically whenever the shop opens, since they'd otherwise sit open behind/overlapping it.")]
    public DeckStatsPanel deckStatsPanel;
    public ActiveComboPanel activeComboPanel;

    [Header("Skip / Continue")]
    [Tooltip("Auto-wired. Leaves the shop and starts the next round. If nothing was bought it's a SKIP, which " +
             "PERMANENTLY improves the shop for the rest of the run: better rarity odds every skip, and an extra " +
             "offer slot every few skips (ShopManager.skipsPerExtraOffer).")]
    public Button skipButton;
    [Tooltip("Optional - shows total skips and how many more until the next extra offer slot (see Skip Info Format).")]
    public TMP_Text skipStreakText;
    [Tooltip("If no Skip Button is assigned above, create a simple one at runtime (bottom of the shop panel) so " +
             "the shop can always be left. Turn off if you deliberately don't want one.")]
    public bool autoCreateSkipButton = true;
    [Tooltip("Button text before anything is bought.")]
    public string skipButtonLabel = "Skip";
    [Tooltip("Button text once something has been bought (leaving is no longer a skip).")]
    public string continueButtonLabel = "Continue";
    [Tooltip("Swap the button's text between the two labels above. Turn off to keep your own text.")]
    public bool swapSkipButtonLabel = true;
    [Tooltip("{0} = total shop skips this run, {1} = skips left until the next extra offer slot, {2} = current offer slots.")]
    public string skipInfoFormat = "Skips: {0}  (+1 slot in {1})";

    [Header("Reroll")]
    [Tooltip("Rerolls the offers for a permanent bump to future score requirements (RoundManager.rerollRequirementGrowth). " +
             "Auto-wired. If empty (and Auto Create is on), a basic one is made at runtime.")]
    public Button rerollButton;
    public bool autoCreateRerollButton = true;
    [Tooltip("{0} = % the requirement goes up per reroll.")]
    public string rerollButtonLabel = "Reroll (+{0:0}% score)";
    [Tooltip("Optional - shows what the next round will require, updated after every reroll.")]
    public TMP_Text nextRequirementText;
    [Tooltip("{0} = next round's score requirement (already formatted, e.g. 12,345 or 1.23e9).")]
    public string nextRequirementFormat = "Next round: {0}";

    /// <summary>How an always-sell slot picks which item from its pool to offer.</summary>
    public enum RotationMode
    {
        CycleEachVisit,  // item 1 this shop, item 2 next shop, ... then back to item 1
        RandomEachVisit, // a random item from the pool every time the shop opens
        TimedWhileOpen   // keeps rotating through the pool every few seconds while the shop is open
    }

    /// <summary>One always-sell button/card. A pool with a single item always sells that item.</summary>
    [System.Serializable]
    public class AlwaysSellSlot
    {
        public string slotName = "Always Sell";
        public bool enabled = true;
        [Tooltip("Items this slot offers. One item = always that item. Several = rotates through them (see Rotation).")]
        public List<AdditiveData> pool = new List<AdditiveData>();
        public RotationMode rotation = RotationMode.CycleEachVisit;
        [Tooltip("Timed While Open only: seconds each item stays up before switching to the next.")]
        public float secondsPerItem = 3f;
        [Tooltip("Random Each Visit only: never offer the same item two shops in a row (if the pool has 2+ items).")]
        public bool avoidRepeats = true;

        [Header("Display - Option A (card)")]
        [Tooltip("A card for this slot's item is spawned here each time the shop opens (hover details + click to buy). " +
                 "Use offerContainer to put it at the end of the offer row, or its own slot object. " +
                 "Ignored if the shop Layout places this slot.")]
        public RectTransform container;

        [Header("Display - Option B (button, used if Container is empty)")]
        [Tooltip("Your own Button - auto-wired. If empty (and Auto Create is on), a basic one is made at runtime.")]
        public Button button;
        public TMP_Text label;
        public Image icon;
        [Tooltip("{0} = the current item's name, {1} = its price (formatted with Price Format).")]
        public string labelFormat = "Buy {0} ({1})";
        public bool autoCreateButton = true;

        // Runtime
        [System.NonSerialized] public int index = -1;
        [System.NonSerialized] public AdditiveData current;
        [System.NonSerialized] public AdditiveCard card;
        [System.NonSerialized] public Coroutine timer;
        [System.NonSerialized] public bool buttonWired;
        [System.NonSerialized] public bool sold;
        [System.NonSerialized] public GameObject soldPlaceholder;
    }

    [Header("Always-Sell Slots")]
    [Tooltip("Master switch for every always-sell slot below.")]
    public bool alwaysSellEnabled = true;
    [Tooltip("Each slot is its own always-available offer (card or button), with a pool of items it can rotate through. " +
             "Each one can be bought once per shop visit.")]
    public List<AlwaysSellSlot> alwaysSellSlots = new List<AlwaysSellSlot>();

    // ---- Legacy single always-sell fields (pre-slots). Converted into the first slot automatically. ----
    [HideInInspector] public AdditiveData alwaysSellItem;
    [HideInInspector] public RectTransform alwaysSellContainer;
    [HideInInspector] public Button alwaysSellButton;
    [HideInInspector] public TMP_Text alwaysSellLabel;
    [HideInInspector] public Image alwaysSellIcon;
    [HideInInspector] public string alwaysSellLabelFormat = "Take {0}";
    [HideInInspector] public bool autoCreateAlwaysSellButton = true;

    private readonly List<AdditiveCard> _spawned = new List<AdditiveCard>();     // random offer cards
    private readonly List<GameObject> _offerSold = new List<GameObject>();       // SOLD stand-ins for offers
    private readonly List<PackCard> _packCards = new List<PackCard>();
    private readonly List<GameObject> _packSold = new List<GameObject>();
    private readonly List<GameObject> _sectionObjects = new List<GameObject>();
    private readonly Dictionary<Transform, Vector3> _originalScales = new Dictionary<Transform, Vector3>();
    private PackOpenOverlay _overlay;
    private readonly List<AdditiveDetailPanel> _suppressedPanels = new List<AdditiveDetailPanel>();
    private bool _packContainerAutoCreated;

    /// <summary>True while a bought pack is being opened (the rest of the shop waits).</summary>
    public bool IsOpeningPack => _overlay != null;

    private bool UsingLayout => useLayout && layout != null;
    private RectTransform Root => layoutRoot != null ? layoutRoot : (panel != null ? (RectTransform)panel.transform : (RectTransform)transform);

    private void Awake()
    {
        if (skipButton != null)
            skipButton.onClick.AddListener(Skip);
        if (rerollButton != null)
            rerollButton.onClick.AddListener(Reroll);
        MigrateLegacyAlwaysSell();

        // The shop's own card panel must never pop up for belt/bottle cards - only for the cards assigned to it.
        if (shopCardDetailPanel != null)
        {
            shopCardDetailPanel.onlyForAssignedCards = true;
            shopCardDetailPanel.drawOnTop = true; // the shop's cards would otherwise draw over it
        }

        // Make every detail panel in the scene listen for hovers - including ones that start switched off
        // (or inside the hidden shop), which Unity never wakes up on its own.
        foreach (var p in FindObjectsOfType<AdditiveDetailPanel>(true))
            p.Init();
    }

#if UNITY_EDITOR
    private void OnValidate() => MigrateLegacyAlwaysSell(); // so the converted slot shows up in the Inspector too
#endif

    /// <summary>Turns the old single always-sell setup into the first slot, once.</summary>
    private void MigrateLegacyAlwaysSell()
    {
        if (alwaysSellItem == null) return;
        if (alwaysSellSlots == null) alwaysSellSlots = new List<AlwaysSellSlot>();
        alwaysSellSlots.Insert(0, new AlwaysSellSlot
        {
            slotName = "Always Sell",
            pool = new List<AdditiveData> { alwaysSellItem },
            container = alwaysSellContainer,
            button = alwaysSellButton,
            label = alwaysSellLabel,
            icon = alwaysSellIcon,
            labelFormat = string.IsNullOrEmpty(alwaysSellLabelFormat) ? "Buy {0} ({1})" : alwaysSellLabelFormat,
            autoCreateButton = autoCreateAlwaysSellButton
        });
        alwaysSellItem = null;
        alwaysSellContainer = null;
        alwaysSellButton = null;
        alwaysSellLabel = null;
        alwaysSellIcon = null;
    }

    /// <summary>
    /// Sets the FIRST slot to always sell just this item (null clears it) - kept for older code.
    /// Takes effect the next time the shop opens.
    /// </summary>
    public void SetAlwaysSellItem(AdditiveData item) => SetSlotPool(0, item != null ? new List<AdditiveData> { item } : new List<AdditiveData>());

    /// <summary>Replaces a slot's pool from code (creating slots up to that index if needed). Takes effect the next time the shop opens.</summary>
    public void SetSlotPool(int slotIndex, List<AdditiveData> pool)
    {
        while (alwaysSellSlots.Count <= slotIndex) alwaysSellSlots.Add(new AlwaysSellSlot());
        alwaysSellSlots[slotIndex].pool = pool ?? new List<AdditiveData>();
        alwaysSellSlots[slotIndex].index = -1;
    }

    private void OnEnable()
    {
        if (roundManager != null)
        {
            roundManager.OnShopOffersReady.AddListener(ShowOffers);
            roundManager.ShopRerolled += OnRerolled;
            roundManager.CoinsChanged += OnCoinsChanged;
            roundManager.OnRoundStarted.AddListener(OnRoundStarted);
        }
    }

    private void OnDisable()
    {
        if (roundManager != null)
        {
            roundManager.OnShopOffersReady.RemoveListener(ShowOffers);
            roundManager.ShopRerolled -= OnRerolled;
            roundManager.CoinsChanged -= OnCoinsChanged;
            roundManager.OnRoundStarted.RemoveListener(OnRoundStarted);
        }
    }

    // Safety net: a new round means the shop is closed, however it was left (e.g. a button wired straight to
    // RoundManager instead of to this shop) - so the normal detail panel always comes back on.
    private void OnRoundStarted(int round) => SuppressNormalPanels(false);

    private void OnCoinsChanged(int coins)
    {
        if (roundManager != null && roundManager.CurrentState == RoundManager.State.Shopping)
            RefreshInfo();
    }

    private ShopManager Shop => roundManager != null ? roundManager.shopManager : null;

    private int PriceOf(AdditiveData data) => Shop != null ? Shop.PriceOf(data) : 0;

    private string FormatPrice(int price) => string.Format(CurrencyFormat(priceFormat), price);

    /// <summary>With a coin icon set, drop the "$" from a format - the icon stands in for it.</summary>
    private string CurrencyFormat(string format) => coinIcon != null && format != null ? format.Replace("$", "").Trim() : format;

    // ---------- Opening the shop ----------

    private void ShowOffers(List<AdditiveData> offers)
    {
        Debug.Log($"[ShopMenuController] ShowOffers received {offers.Count} offer(s).");

        if (offerCardPrefab == null)
        {
            Debug.LogError($"[ShopMenuController] '{name}' has no offerCardPrefab assigned - can't spawn shop offers.", this);
            return;
        }
        if (panel == null)
        {
            Debug.LogError($"[ShopMenuController] '{name}' has no panel (LerpPanel) assigned - can't show the shop.", this);
            return;
        }
        if (offerContainer == null && !UsingLayout)
        {
            Debug.LogError($"[ShopMenuController] '{name}' has no offerContainer (and no Layout) - offer cards would have nowhere to go.", this);
            return;
        }
        if (offerContainer != null && !UsingLayout && offerContainer.GetComponent<HorizontalLayoutGroup>() == null)
        {
            Debug.LogWarning($"[ShopMenuController] '{offerContainer.name}' has no HorizontalLayoutGroup component - " +
                              "offer cards will all spawn at the same position and stack on top of each other. " +
                              "Add one in the Inspector, or assign a Shop Layout.", offerContainer);
        }

        // Close any other menus that shouldn't sit open at the same time as the shop.
        deckStatsPanel?.Hide();
        activeComboPanel?.Hide();

        // Activate the panel FIRST so containers are active in the hierarchy before
        // any cards are parented under them - see class comment above.
        panel.Show();
        SuppressNormalPanels(true);

        EnsureSkipButton();
        EnsureRerollButton();
        EnsureCoinsText();

        ClearSpawned();
        BuildSections();
        SpawnOffers(offers);
        RefreshAlwaysSell();
        SpawnPacks(Shop != null ? Shop.GeneratePackOffers() : new List<AdditivePack>());
        ApplyLayoutToUI();
        RefreshInfo();

        // Force an immediate layout pass rather than waiting for Unity's next automatic rebuild.
        RebuildContainers();

        Debug.Log($"[ShopMenuController] Spawned {_spawned.Count} offer card(s), {_packCards.Count} pack(s).");
    }

    private void RebuildContainers()
    {
        if (offerContainer != null) LayoutRebuilder.ForceRebuildLayoutImmediate(offerContainer);
        if (packContainer != null) LayoutRebuilder.ForceRebuildLayoutImmediate(packContainer);
        foreach (var slot in alwaysSellSlots)
            if (slot?.container != null && slot.container != offerContainer)
                LayoutRebuilder.ForceRebuildLayoutImmediate(slot.container);
    }

    /// <summary>Reroll: swap only the random offer cards - always-sell slots and packs stay.</summary>
    private void OnRerolled(List<AdditiveData> offers)
    {
        ClearRandomOffers();
        SpawnOffers(offers);

        // Keep always-sell cards that share the offer row at the end of it.
        foreach (var slot in alwaysSellSlots)
        {
            if (slot == null || slot.container != offerContainer) continue;
            if (slot.card != null && slot.card.transform.parent == offerContainer) slot.card.transform.SetAsLastSibling();
            if (slot.soldPlaceholder != null && slot.soldPlaceholder.transform.parent == offerContainer) slot.soldPlaceholder.transform.SetAsLastSibling();
        }

        if (offerContainer != null) LayoutRebuilder.ForceRebuildLayoutImmediate(offerContainer);
        RefreshInfo();
    }

    public void Reroll()
    {
        if (roundManager == null || IsOpeningPack) return;
        if (!roundManager.RerollShop())
            Debug.Log("[ShopMenuController] Can't reroll right now (not shopping, or out of rerolls for this shop).", this);
    }

    /// <summary>Updates coins, price tags/affordability, the skip/continue + reroll buttons and the info texts.</summary>
    private void RefreshInfo()
    {
        if (roundManager == null) return;

        if (coinsText != null)
        {
            string text = string.Format(CurrencyFormat(coinsFormat), roundManager.Coins);
            var earned = roundManager.LastEarnings;
            if (!string.IsNullOrEmpty(earnedFormat) && earned.Total > 0)
                text += string.Format(earnedFormat, earned.Total, earned.win, earned.attempts, earned.score);
            coinsText.text = text;
            ShopUI.SetIconBeside(coinsText, coinIcon, coinIconScale, coinIconGap);
        }

        if (skipStreakText != null && Shop != null)
        {
            var sm = Shop;
            int skips = roundManager.ShopSkips;
            int slots = sm.OfferCountFor(skips);
            bool atMax = slots >= sm.maxOfferCount || sm.skipsPerExtraOffer <= 0;
            int left = atMax ? 0 : sm.skipsPerExtraOffer - (skips % sm.skipsPerExtraOffer);
            skipStreakText.text = atMax
                ? $"Skips: {skips}  (max offer slots)"
                : string.Format(skipInfoFormat, skips, left, slots);
        }

        if (skipButton != null && swapSkipButtonLabel)
        {
            var label = skipButton.GetComponentInChildren<TMP_Text>();
            if (label != null) label.text = roundManager.BoughtThisShop ? continueButtonLabel : skipButtonLabel;
        }

        if (rerollButton != null)
        {
            rerollButton.interactable = roundManager.CanReroll;
            var label = rerollButton.GetComponentInChildren<TMP_Text>();
            if (label != null)
                label.text = string.Format(rerollButtonLabel, (roundManager.rerollRequirementGrowth - 1f) * 100f);
        }

        if (nextRequirementText != null)
            nextRequirementText.text = string.Format(nextRequirementFormat, ScoreFormat.Big(roundManager.NextRoundRequirement));

        RefreshAffordability();
    }

    private void RefreshAffordability()
    {
        foreach (var card in _spawned)
            if (card != null) ShowPrice(card.Rect, PriceOf(card.data));

        foreach (var slot in alwaysSellSlots)
        {
            if (slot == null || slot.sold || slot.current == null) continue;
            int price = PriceOf(slot.current);
            if (slot.card != null) ShowPrice(slot.card.Rect, price);
            if (slot.button != null && slot.card == null)
            {
                slot.button.interactable = roundManager.CanAfford(price);
                UpdateSlotVisuals(slot);
            }
        }

        foreach (var pc in _packCards)
            if (pc != null && pc.Pack != null) ShowPrice(pc.Rect, pc.Pack.price);
    }

    private void ShowPrice(RectTransform card, int price)
    {
        bool afford = roundManager.CanAfford(price);
        var tag = ShopUI.AttachPriceTag(card, priceTagFontSize);
        tag.text = FormatPrice(price);
        tag.color = afford ? affordableColor : tooExpensiveColor;
        ShopUI.SetIconBeside(tag, coinIcon, coinIconScale, coinIconGap);
        ShopUI.SetDimmed(card.gameObject, !afford, tooExpensiveAlpha);
    }

    // ---------- Layout ----------

    private ShopLayout.Placement PlacementFor(ShopElement element, int index)
    {
        if (!UsingLayout) return null;
        var p = layout.Find(element, index);
        return p != null && p.controlled ? p : null;
    }

    private Vector2 RootSize => Root.rect.size;

    /// <summary>Puts a spawned element at its layout position. Returns false if the layout doesn't place it.</summary>
    private bool Place(RectTransform rect, ShopElement element, int index, float baseScale)
    {
        var p = PlacementFor(element, index);
        if (p == null) return false;
        var factor = layout.ScaleFactor(RootSize);
        ShopUI.PlaceInRoot(rect, Root, Vector2.Scale(p.position, factor));
        rect.localScale = Vector3.one * baseScale * p.scale * layout.SizeFactor(RootSize);
        return true;
    }

    /// <summary>Moves the scene's own buttons/texts if the layout has a position for them.</summary>
    private void ApplyLayoutToUI()
    {
        if (!UsingLayout) return;
        PlaceExisting(rerollButton != null ? (RectTransform)rerollButton.transform : null, ShopElement.RerollButton);
        PlaceExisting(skipButton != null ? (RectTransform)skipButton.transform : null, ShopElement.ContinueButton);
        PlaceExisting(coinsText != null ? coinsText.rectTransform : null, ShopElement.CoinsText);
        PlaceExisting(nextRequirementText != null ? nextRequirementText.rectTransform : null, ShopElement.NextRequirementText);
        PlaceExisting(skipStreakText != null ? skipStreakText.rectTransform : null, ShopElement.SkipInfoText);
    }

    private void PlaceExisting(RectTransform rect, ShopElement element, int index = 0)
    {
        if (rect == null) return;
        var p = PlacementFor(element, index);
        if (p == null) return;

        if (!_originalScales.TryGetValue(rect, out var original))
        {
            original = rect.localScale;
            _originalScales[rect] = original;
        }
        ShopUI.PlaceInRoot(rect, Root, Vector2.Scale(p.position, layout.ScaleFactor(RootSize)));
        rect.localScale = original * p.scale * layout.SizeFactor(RootSize);
    }

    /// <summary>Draws the layout's section boxes (e.g. "Additives", "Packs") behind the shop items.</summary>
    private void BuildSections()
    {
        if (!UsingLayout || layout.sections == null) return;
        var factor = layout.ScaleFactor(RootSize);
        float sizeFactor = layout.SizeFactor(RootSize);

        int sibling = Mathf.Clamp(sectionSiblingIndex, 0, Root.childCount);
        foreach (var section in layout.sections)
        {
            if (section == null) continue;
            var box = ShopUI.CreateImage($"Section {section.title} (auto)", Root, section.color);
            var rect = box.rectTransform;
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = Vector2.Scale(section.position, factor);
            rect.sizeDelta = Vector2.Scale(section.size, factor);
            rect.SetSiblingIndex(sibling++);

            if (section.showTitle && !string.IsNullOrEmpty(section.title))
            {
                var title = ShopUI.CreateText("Title", rect, section.title, section.titleSize * sizeFactor, TextAlignmentOptions.Top);
                title.color = section.titleColor;
                title.fontStyle = FontStyles.Bold;
                var tr = title.rectTransform;
                tr.anchorMin = new Vector2(0f, 1f);
                tr.anchorMax = new Vector2(1f, 1f);
                tr.pivot = new Vector2(0.5f, 1f);
                tr.sizeDelta = new Vector2(0f, section.titleSize * sizeFactor * 1.5f);
                tr.anchoredPosition = new Vector2(0f, -8f * sizeFactor);
            }
            _sectionObjects.Add(box.gameObject);
        }
    }

    // ---------- Offers ----------

    private void SpawnOffers(List<AdditiveData> offers)
    {
        for (int i = 0; i < offers.Count; i++)
        {
            var data = offers[i];
            bool placed = PlacementFor(ShopElement.Offer, i) != null;
            var parent = placed || offerContainer == null ? Root : offerContainer;

            var card = Instantiate(offerCardPrefab, parent);
            card.draggable = false;
            card.detailPanel = shopCardDetailPanel;
            card.instance = new AdditiveInstance(data);
            card.Rect.localScale = Vector3.one * offerCardScale;
            Place(card.Rect, ShopElement.Offer, i, offerCardScale);

            card.OnCardClicked += c => BuyOffer(c);
            _spawned.Add(card);
        }
        RefreshAffordability();
    }

    private void BuyOffer(AdditiveCard card)
    {
        if (card == null || IsOpeningPack || roundManager == null) return;
        if (!roundManager.TryBuyAdditive(card.data))
        {
            StartCoroutine(Shake(card.Rect));
            return;
        }

        _offerSold.Add(ShopUI.CreateSoldPlaceholder(card.Rect, soldLabel).gameObject);
        _spawned.Remove(card);
        Destroy(card.gameObject);
        RefreshInfo();
    }

    /// <summary>Quick wiggle for "can't afford that". Rotates rather than moves, so layout groups don't fight it.</summary>
    private IEnumerator Shake(RectTransform rect)
    {
        const float duration = 0.3f;
        for (float t = 0f; t < duration && rect != null; t += Time.unscaledDeltaTime)
        {
            float angle = Mathf.Sin(t * 60f) * 6f * (1f - t / duration);
            rect.localRotation = Quaternion.Euler(0f, 0f, angle);
            yield return null;
        }
        if (rect != null) rect.localRotation = Quaternion.identity;
    }

    /// <summary>Call from a "skip"/"continue" button. Same as Leave().</summary>
    public void Skip() => Leave();

    /// <summary>Leaves the shop and starts the next round (a skip if nothing was bought).</summary>
    public void Leave()
    {
        if (IsOpeningPack || roundManager == null) return;

        // Tell RoundManager FIRST, then clear this panel's cards and Hide() LAST. LeaveShop() can, depending on
        // how the next round resolves, end up synchronously re-invoking OnShopOffersReady (ShowOffers()) before
        // this method returns - if Hide() ran first, that re-entrant Show() would cancel the close animation
        // before it ever rendered a frame. Calling Hide() last guarantees it's the final word on this panel.
        // Normal detail panel back on BEFORE LeaveShop(), since that can re-open the shop (see above), which
        // turns it off again - doing it after would wrongly switch it back on in a reopened shop.
        SuppressNormalPanels(false);
        roundManager.LeaveShop();
        ClearSpawned();
        panel.Hide();
    }

    /// <summary>Turns every additive detail panel except the shop's own off (true) or back on (false).</summary>
    private void SuppressNormalPanels(bool suppress)
    {
        foreach (var p in _suppressedPanels)
            if (p != null) p.SetSuppressed(false);
        _suppressedPanels.Clear();

        if (!suppress || !disableNormalPanelInShop) return;

        foreach (var p in FindObjectsOfType<AdditiveDetailPanel>(true))
        {
            if (p == null || p == shopCardDetailPanel) continue;
            p.SetSuppressed(true);
            _suppressedPanels.Add(p);
        }
    }

    /// <summary>Removes just the random offer cards and their SOLD stand-ins (used by reroll).</summary>
    private void ClearRandomOffers()
    {
        foreach (var c in _spawned)
        {
            if (c == null) continue;
            c.transform.SetParent(null); // detach now so the same-frame layout rebuild doesn't count it
            Destroy(c.gameObject);
        }
        _spawned.Clear();
        DestroyAll(_offerSold);
    }

    private static void DestroyAll(List<GameObject> objects)
    {
        foreach (var go in objects)
        {
            if (go == null) continue;
            go.transform.SetParent(null);
            Destroy(go);
        }
        objects.Clear();
    }

    private void ClearSpawned()
    {
        foreach (var c in _spawned)
            if (c != null) Destroy(c.gameObject);
        _spawned.Clear();
        DestroyAll(_offerSold);

        foreach (var pc in _packCards)
            if (pc != null) { pc.transform.SetParent(null); Destroy(pc.gameObject); }
        _packCards.Clear();
        DestroyAll(_packSold);
        DestroyAll(_sectionObjects);

        if (_overlay != null) Destroy(_overlay.gameObject);
        _overlay = null;

        foreach (var slot in alwaysSellSlots)
        {
            if (slot == null) continue;
            if (slot.timer != null) { StopCoroutine(slot.timer); slot.timer = null; }
            if (slot.card != null)
            {
                slot.card.transform.SetParent(null); // detach now so a same-frame layout rebuild doesn't count it
                Destroy(slot.card.gameObject);
            }
            slot.card = null;
            if (slot.soldPlaceholder != null)
            {
                slot.soldPlaceholder.transform.SetParent(null);
                Destroy(slot.soldPlaceholder);
            }
            slot.soldPlaceholder = null;
            slot.sold = false;
        }

        // Extra safety net: destroy ANY leftover children of the offer container too, not just what the lists
        // were tracking - guarantees a clean slate even if tracking somehow got out of sync.
        if (offerContainer != null)
            for (int i = offerContainer.childCount - 1; i >= 0; i--)
                Destroy(offerContainer.GetChild(i).gameObject);
        if (_packContainerAutoCreated && packContainer != null) // never wipe a container you built (it may hold a title etc.)
            for (int i = packContainer.childCount - 1; i >= 0; i--)
                Destroy(packContainer.GetChild(i).gameObject);
    }

    // ---------- Packs ----------

    private void SpawnPacks(List<AdditivePack> packs)
    {
        for (int i = 0; i < packs.Count; i++)
        {
            var pack = packs[i];
            if (pack == null) continue;

            bool placed = PlacementFor(ShopElement.Pack, i) != null;
            var parent = placed ? Root : EnsurePackContainer();

            var card = packCardPrefab != null ? Instantiate(packCardPrefab, parent) : PackCard.CreateDefault(parent, defaultPackCardSize);
            card.detailPanel = shopPackDetailPanel;
            card.Setup(pack, packCardScale);
            if (Place(card.Rect, ShopElement.Pack, i, packCardScale))
                card.Setup(pack, card.Rect.localScale.x); // hover scales from the layout's size, not the default

            card.OnClicked += BuyPack;
            _packCards.Add(card);
        }
        RefreshAffordability();
    }

    /// <summary>packContainer, or a basic row under the offer row if none was assigned.</summary>
    private RectTransform EnsurePackContainer()
    {
        if (packContainer != null) return packContainer;

        packContainer = ShopUI.CreateRect("PackContainer (auto)", Root);
        _packContainerAutoCreated = true;
        packContainer.anchorMin = packContainer.anchorMax = new Vector2(0.5f, 0.3f);
        packContainer.sizeDelta = new Vector2(1200f, defaultPackCardSize.y);
        var row = packContainer.gameObject.AddComponent<HorizontalLayoutGroup>();
        row.childAlignment = TextAnchor.MiddleCenter;
        row.childControlWidth = row.childControlHeight = false;
        row.childForceExpandWidth = row.childForceExpandHeight = false;
        row.spacing = 40f + defaultPackCardSize.x * (packCardScale - 1f);
        return packContainer;
    }

    private void BuyPack(PackCard card)
    {
        if (card == null || card.Pack == null || IsOpeningPack || roundManager == null) return;

        var pack = card.Pack;
        var cards = roundManager.TryBuyPack(pack);
        if (cards == null)
        {
            StartCoroutine(Shake(card.Rect));
            return;
        }

        _packSold.Add(ShopUI.CreateSoldPlaceholder(card.Rect, soldLabel).gameObject);
        _packCards.Remove(card);
        Destroy(card.gameObject);
        RefreshInfo();

        _overlay = PackOpenOverlay.Open(Root, pack, cards, offerCardPrefab, packRevealCardScale, kept =>
        {
            roundManager.ClaimPackCards(kept);
            _overlay = null;
            RefreshInfo();
        }, shopCardDetailPanel);
    }

    // ---------- Always-sell slots ----------

    /// <summary>Picks each slot's item for this shop visit and shows it as a card or button.</summary>
    private void RefreshAlwaysSell()
    {
        for (int i = 0; i < alwaysSellSlots.Count; i++)
        {
            var slot = alwaysSellSlots[i];
            if (slot == null) continue;

            slot.sold = false;
            var usable = slot.pool != null ? slot.pool.FindAll(a => a != null) : new List<AdditiveData>();
            bool active = alwaysSellEnabled && slot.enabled && usable.Count > 0;
            slot.current = active ? ChooseItem(slot, usable) : null;

            ShowSlot(slot, i, active);

            if (active && slot.rotation == RotationMode.TimedWhileOpen && usable.Count > 1)
                slot.timer = StartCoroutine(RotateWhileOpen(slot));
        }
    }

    private AdditiveData ChooseItem(AlwaysSellSlot slot, List<AdditiveData> usable)
    {
        switch (slot.rotation)
        {
            case RotationMode.RandomEachVisit:
            {
                int pick = Random.Range(0, usable.Count);
                if (slot.avoidRepeats && usable.Count > 1 && pick == slot.index)
                    pick = (pick + 1 + Random.Range(0, usable.Count - 1)) % usable.Count;
                slot.index = pick;
                break;
            }
            default: // CycleEachVisit, and the starting item for TimedWhileOpen
                slot.index = (slot.index + 1) % usable.Count;
                break;
        }
        return usable[Mathf.Clamp(slot.index, 0, usable.Count - 1)];
    }

    private IEnumerator RotateWhileOpen(AlwaysSellSlot slot)
    {
        while (!slot.sold)
        {
            float wait = Mathf.Max(0.25f, slot.secondsPerItem);
            for (float t = 0f; t < wait; t += Time.unscaledDeltaTime) yield return null;
            if (slot.sold) yield break;

            var usable = slot.pool.FindAll(a => a != null);
            if (usable.Count == 0) yield break;
            slot.index = (slot.index + 1) % usable.Count;
            slot.current = usable[slot.index];
            UpdateSlotVisuals(slot);
            RefreshAffordability();
        }
    }

    private void ShowSlot(AlwaysSellSlot slot, int slotIndex, bool active)
    {
        bool placed = PlacementFor(ShopElement.AlwaysSell, slotIndex) != null;

        // Option A: a real offer card (also used whenever the layout places this slot).
        if (slot.container != null || (placed && slot.button == null))
        {
            if (slot.button != null) slot.button.gameObject.SetActive(false);
            if (!active) return;

            var card = Instantiate(offerCardPrefab, placed ? Root : slot.container);
            card.draggable = false;
            card.detailPanel = shopCardDetailPanel;
            card.Rect.localScale = Vector3.one * offerCardScale;
            Place(card.Rect, ShopElement.AlwaysSell, slotIndex, offerCardScale);
            card.OnCardClicked += _ => BuyAlwaysSell(slot);
            slot.card = card;
            UpdateSlotVisuals(slot);
            return;
        }

        // Option B: a button (assigned, or created on the fly - stacked upward so several don't overlap).
        if (slot.button == null && active && slot.autoCreateButton)
        {
            slot.button = CreateRuntimeButton($"AlwaysSellButton_{slotIndex} (auto)", "", new Vector2(150f, 50f + slotIndex * 74f));
            slot.label = slot.button.GetComponentInChildren<TMP_Text>();
        }
        if (slot.button == null) return;

        if (!slot.buttonWired)
        {
            slot.button.onClick.AddListener(() => BuyAlwaysSell(slot));
            slot.buttonWired = true;
        }

        slot.button.gameObject.SetActive(active);
        PlaceExisting((RectTransform)slot.button.transform, ShopElement.AlwaysSell, slotIndex);
        if (active) UpdateSlotVisuals(slot);
    }

    private void BuyAlwaysSell(AlwaysSellSlot slot)
    {
        if (!alwaysSellEnabled || slot == null || !slot.enabled || slot.sold || slot.current == null) return;
        if (IsOpeningPack || roundManager == null) return;

        // Whatever the slot is showing right now (matters for Timed While Open).
        if (!roundManager.TryBuyAdditive(slot.current))
        {
            if (slot.card != null) StartCoroutine(Shake(slot.card.Rect));
            else if (slot.button != null) StartCoroutine(Shake((RectTransform)slot.button.transform));
            return;
        }

        slot.sold = true;
        if (slot.timer != null) { StopCoroutine(slot.timer); slot.timer = null; }

        if (slot.card != null)
        {
            slot.soldPlaceholder = ShopUI.CreateSoldPlaceholder(slot.card.Rect, soldLabel).gameObject;
            Destroy(slot.card.gameObject);
            slot.card = null;
        }
        else if (slot.button != null)
        {
            slot.button.interactable = false;
            if (slot.label != null) slot.label.text = soldLabel;
        }
        RefreshInfo();
    }

    /// <summary>Points the slot's card/button at its current item.</summary>
    private void UpdateSlotVisuals(AlwaysSellSlot slot)
    {
        if (slot.current == null) return;

        if (slot.card != null)
        {
            slot.card.instance = new AdditiveInstance(slot.current); // also refreshes art/rarity/popularity cue
            ShowPrice(slot.card.Rect, PriceOf(slot.current));
        }

        if (slot.label != null)
            slot.label.text = slot.sold ? soldLabel
                : string.Format(slot.labelFormat, slot.current.additiveName, FormatPrice(PriceOf(slot.current)));
        if (slot.icon != null)
        {
            slot.icon.enabled = slot.current.icon != null;
            if (slot.current.icon != null) slot.icon.sprite = slot.current.icon;
        }
    }

    // ---------- Fallback buttons / texts ----------

    /// <summary>Creates a basic Reroll button (above the Skip button) if none was assigned.</summary>
    private void EnsureRerollButton()
    {
        if (rerollButton != null || !autoCreateRerollButton) return;
        rerollButton = CreateRuntimeButton("RerollButton (auto)", "Reroll", new Vector2(-150f, 124f));
        rerollButton.onClick.AddListener(Reroll);
    }

    /// <summary>Creates a basic Skip/Continue button on the shop panel if none was assigned (and autoCreateSkipButton is on).</summary>
    private void EnsureSkipButton()
    {
        if (skipButton != null || !autoCreateSkipButton) return;
        skipButton = CreateRuntimeButton("SkipButton (auto)", skipButtonLabel, new Vector2(-150f, 50f));
        skipButton.onClick.AddListener(Skip);
    }

    /// <summary>Creates a basic coins label at the top of the shop panel if none was assigned.</summary>
    private void EnsureCoinsText()
    {
        if (coinsText != null || !autoCreateCoinsText) return;
        coinsText = ShopUI.CreateText("CoinsText (auto)", panel.transform, "", 48f);
        var rect = coinsText.rectTransform;
        rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 1f);
        rect.pivot = new Vector2(0.5f, 1f);
        rect.sizeDelta = new Vector2(700f, 70f);
        rect.anchoredPosition = new Vector2(0f, -30f);
        coinsText.fontStyle = FontStyles.Bold;
        coinsText.color = affordableColor;
    }

    /// <summary>
    /// Minimal runtime button anchored to the bottom-center of the shop panel. Only a fallback so the feature
    /// works with zero scene setup - for a styled button, build one in the scene and drag it into the matching
    /// field instead.
    /// </summary>
    private Button CreateRuntimeButton(string objectName, string label, Vector2 anchoredPosition)
    {
        var button = ShopUI.CreateButton(objectName, panel.transform, label, new Vector2(260f, 64f));
        var rect = (RectTransform)button.transform;
        rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0f);
        rect.pivot = new Vector2(0.5f, 0f);
        rect.anchoredPosition = anchoredPosition;
        return button;
    }

    private void OnDestroy()
    {
        SuppressNormalPanels(false); // never leave the normal panel switched off
        if (_packContainerAutoCreated && packContainer != null) Destroy(packContainer.gameObject);
    }
}