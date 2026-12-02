using System.Collections.Generic;
using UnityEngine;

/// <summary>Every thing in the shop that the layout can place.</summary>
public enum ShopElement
{
    Offer,            // index = offer slot (0 = first random offer)
    AlwaysSell,       // index = ShopMenuController.alwaysSellSlots index
    Pack,             // index = pack slot
    RerollButton,
    ContinueButton,   // the Skip / Continue button
    CoinsText,
    NextRequirementText,
    SkipInfoText
}

/// <summary>
/// Where everything in the shop goes. Edit it visually with Soda > Shop Layout Editor, then assign it to
/// ShopMenuController's Layout field.
///
/// Positions are the CENTER of each element, measured from the center of the shop panel, in
/// referenceSize units. At runtime they're scaled to the panel's real size, so the layout holds up at
/// other resolutions.
/// </summary>
[CreateAssetMenu(fileName = "ShopLayout", menuName = "Soda/Shop Layout")]
public class ShopLayout : ScriptableObject
{
    [System.Serializable]
    public class Placement
    {
        public ShopElement element;
        public int index;
        [Tooltip("If off, this element is left where the scene / layout groups put it.")]
        public bool controlled = true;
        public Vector2 position;
        [Tooltip("Multiplies the element's normal scale (e.g. Offer Card Scale).")]
        public float scale = 1f;
    }

    /// <summary>A labeled background box, e.g. "Additives" and "Packs", drawn behind the shop items.</summary>
    [System.Serializable]
    public class Section
    {
        public string title = "Section";
        public bool showTitle = true;
        public Vector2 position;
        public Vector2 size = new Vector2(600f, 400f);
        public Color color = new Color(1f, 1f, 1f, 0.08f);
        public Color titleColor = Color.white;
        public float titleSize = 36f;
    }

    [Tooltip("The panel size this layout was designed at. Use the editor's \"Match Shop Panel\" to copy the real one.")]
    public Vector2 referenceSize = new Vector2(1920f, 1080f);
    public List<Placement> placements = new List<Placement>();
    public List<Section> sections = new List<Section>();

    public Placement Find(ShopElement element, int index = 0)
    {
        foreach (var p in placements)
            if (p != null && p.element == element && p.index == index) return p;
        return null;
    }

    /// <summary>Layout units -> the real panel's local units.</summary>
    public Vector2 ScaleFactor(Vector2 rootSize)
    {
        if (referenceSize.x <= 0f || referenceSize.y <= 0f || rootSize.x <= 0f || rootSize.y <= 0f) return Vector2.one;
        return new Vector2(rootSize.x / referenceSize.x, rootSize.y / referenceSize.y);
    }

    /// <summary>Uniform scale for element sizes (the smaller axis, so nothing grows past the panel).</summary>
    public float SizeFactor(Vector2 rootSize)
    {
        var f = ScaleFactor(rootSize);
        return Mathf.Min(f.x, f.y);
    }

    public static string Label(ShopElement element, int index)
    {
        switch (element)
        {
            case ShopElement.Offer: return $"Offer {index + 1}";
            case ShopElement.AlwaysSell: return $"Always Sell {index + 1}";
            case ShopElement.Pack: return $"Pack {index + 1}";
            case ShopElement.RerollButton: return "Reroll";
            case ShopElement.ContinueButton: return "Skip / Continue";
            case ShopElement.CoinsText: return "Coins";
            case ShopElement.NextRequirementText: return "Next Requirement";
            case ShopElement.SkipInfoText: return "Skip Info";
            default: return element.ToString();
        }
    }

    public static bool IsIndexed(ShopElement element) =>
        element == ShopElement.Offer || element == ShopElement.AlwaysSell || element == ShopElement.Pack;
}
