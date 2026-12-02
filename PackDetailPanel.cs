using System.Collections.Generic;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>
/// Shows a pack's details while its card is hovered in the shop: name, description, price and what's inside
/// (guaranteed cards, how many random ones and where they come from, and whether the player keeps all or picks).
///
/// Setup: build a UI panel the way you like, put this on it, and drag its texts/image into the fields below
/// (any you leave empty are skipped). Then drag the panel into ShopMenuController > Shop Pack Detail Panel.
/// The shop's pack cards call Show/Hide on it directly.
/// </summary>
public class PackDetailPanel : MonoBehaviour
{
    [Tooltip("The part that gets shown and hidden. Empty = this object itself.")]
    public GameObject panelRoot;
    public TMP_Text nameText;
    public TMP_Text descriptionText;
    [Tooltip("What's inside: keep all / pick, guaranteed cards, random cards.")]
    public TMP_Text contentsText;
    public TMP_Text priceText;
    [Tooltip("The pack's icon. Hidden automatically if the pack has none.")]
    public Image iconImage;

    [Header("Price")]
    [Tooltip("{0} = price.")]
    public string priceFormat = "Price: ${0}";
    [Tooltip("Optional coin picture shown left of the price. When set, any $ in Price Format is left out.")]
    public Sprite coinIcon;
    [Range(0.3f, 3f)] public float coinIconScale = 1f;

    [Header("Draw Order")]
    [Tooltip("Draw this panel above the shop (and everything else) no matter where it sits in the hierarchy.")]
    public bool drawOnTop = true;
    [Tooltip("Higher = drawn later (on top). Raise it if something still covers the panel.")]
    public int sortingOrder = 100;

    [Header("Contents")]
    [Tooltip("For packs with their own random pool: list at most this many of its cards by name.")]
    [Min(0)] public int maxPoolNamesShown = 6;

    private PackCard _owner;

    private GameObject Root => panelRoot != null ? panelRoot : gameObject;

    private void Start()
    {
        if (_owner == null) Root.SetActive(false); // start hidden
    }

    /// <summary>Shows a pack's details. from = the card asking (so only that card can hide it again).</summary>
    public void Show(AdditivePack pack, PackCard from = null)
    {
        if (pack == null) return;
        _owner = from;
        Root.SetActive(true);
        if (drawOnTop) ShopUI.DrawOnTop(Root, sortingOrder);

        if (nameText != null) nameText.text = pack.DisplayName;
        if (descriptionText != null)
        {
            descriptionText.text = pack.description;
            descriptionText.gameObject.SetActive(!string.IsNullOrEmpty(pack.description));
        }
        if (iconImage != null)
        {
            iconImage.enabled = pack.icon != null;
            if (pack.icon != null) iconImage.sprite = pack.icon;
        }
        if (contentsText != null) contentsText.text = DescribeContents(pack);
        if (priceText != null)
        {
            string format = coinIcon != null ? priceFormat.Replace("$", "") : priceFormat;
            priceText.text = string.Format(format, pack.price);
            ShopUI.SetIconBeside(priceText, coinIcon, coinIconScale);
        }
    }

    /// <summary>Hides the panel. With from set, only hides if that card is the one being shown.</summary>
    public void Hide(PackCard from = null)
    {
        if (from != null && from != _owner) return;
        _owner = null;
        Root.SetActive(false);
    }

    private string DescribeContents(AdditivePack pack)
    {
        var sb = new StringBuilder();
        sb.Append(pack.pickMode == PackPickMode.KeepAll
            ? $"{pack.TotalCards} card{(pack.TotalCards == 1 ? "" : "s")} - you keep them all"
            : $"{pack.TotalCards} cards - you pick {pack.KeepCount} to keep");

        string guaranteed = NameList(pack.guaranteed, int.MaxValue);
        if (guaranteed.Length > 0)
            sb.Append("\nAlways includes: ").Append(guaranteed);

        if (pack.randomCount > 0)
        {
            bool ownPool = pack.randomPool != null && pack.randomPool.Exists(a => a != null);
            string source = ownPool ? NameList(pack.randomPool, maxPoolNamesShown) : "any card in the shop";
            sb.Append($"\n+{pack.randomCount} random from ").Append(source);
        }
        return sb.ToString();
    }

    /// <summary>"Lemon, Salt x2, Mint" - repeats grouped, first-seen order kept, at most max names then "+N more".</summary>
    private static string NameList(List<AdditiveData> list, int max)
    {
        if (list == null) return "";
        var order = new List<string>();
        var counts = new Dictionary<string, int>();
        foreach (var a in list)
        {
            if (a == null) continue;
            string n = string.IsNullOrEmpty(a.additiveName) ? a.name : a.additiveName;
            if (counts.ContainsKey(n)) counts[n]++;
            else { counts[n] = 1; order.Add(n); }
        }

        var parts = new List<string>();
        for (int i = 0; i < order.Count && i < max; i++)
            parts.Add(counts[order[i]] > 1 ? $"{order[i]} x{counts[order[i]]}" : order[i]);
        if (order.Count > max) parts.Add($"+{order.Count - max} more");
        return string.Join(", ", parts);
    }
}