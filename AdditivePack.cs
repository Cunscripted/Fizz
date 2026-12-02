using System.Collections.Generic;
using UnityEngine;

/// <summary>How the player gets the cards out of an opened pack.</summary>
public enum PackPickMode
{
    KeepAll,    // every card in the pack goes straight into the deck
    ChooseSome  // the player sees every card and picks chooseCount of them to keep
}

/// <summary>
/// A bundle of additives sold in the shop's pack section. Create via Assets > Create > Soda > Pack,
/// or the Packs tab of Soda > Additive & Modifier Editor (also Soda > Pack Editor).
///
/// A pack's cards = every entry in Guaranteed (list one twice for two copies) + Random Count cards
/// rolled from Random Pool (or the shop's whole additive pool when that's empty), weighted by rarity.
/// </summary>
[CreateAssetMenu(fileName = "New Pack", menuName = "Soda/Pack")]
public class AdditivePack : ScriptableObject
{
    [Header("Identity")]
    public string packName;
    [TextArea] public string description;
    public Sprite icon;
    [Tooltip("Background color of the pack card in the shop.")]
    public Color tint = new Color(0.25f, 0.55f, 0.85f, 1f);
    [Tooltip("Used for the pack card's rarity shine (if its prefab has one). Doesn't affect what's inside.")]
    public Rarity rarity = Rarity.Common;

    [Header("Shop")]
    [Min(0)] public int price = 6;
    [Tooltip("How often this pack is picked for a shop's pack slots, relative to the other packs. 0 = never offered.")]
    [Min(0f)] public float shopWeight = 1f;

    [Header("Contents")]
    public PackPickMode pickMode = PackPickMode.KeepAll;
    [Tooltip("Choose Some only: how many cards the player keeps.")]
    [Min(1)] public int chooseCount = 1;
    [Tooltip("Always in the pack. List one more than once for several copies.")]
    public List<AdditiveData> guaranteed = new List<AdditiveData>();

    [Header("Random Cards")]
    [Min(0)] public int randomCount = 2;
    [Tooltip("Random cards come from here. Leave empty to use the shop's whole additive pool.")]
    public List<AdditiveData> randomPool = new List<AdditiveData>();
    [Tooltip("If off, the random cards in one pack are all different (as long as the pool is big enough).")]
    public bool allowDuplicates = false;
    [Tooltip("If on, the shop's rarity boosts (fast wins, skips) also apply to this pack's random cards.")]
    public bool useShopRarityBoost = true;
    [Tooltip("If on, use the weights below instead of the shop's rarity weights.")]
    public bool useCustomWeights = false;
    public float commonWeight = 100f;
    public float uncommonWeight = 40f;
    public float rareWeight = 12f;
    public float legendaryWeight = 3f;

    public string DisplayName => string.IsNullOrEmpty(packName) ? name : packName;

    public int GuaranteedCount
    {
        get
        {
            int n = 0;
            if (guaranteed != null) foreach (var a in guaranteed) if (a != null) n++;
            return n;
        }
    }

    /// <summary>Cards in one opened pack (assuming the random pool is big enough).</summary>
    public int TotalCards => GuaranteedCount + Mathf.Max(0, randomCount);

    /// <summary>How many cards the player ends up keeping.</summary>
    public int KeepCount => pickMode == PackPickMode.KeepAll ? TotalCards : Mathf.Min(Mathf.Max(1, chooseCount), TotalCards);

    /// <summary>Short contents line for the shop card, e.g. "3 cards" or "Pick 1 of 3".</summary>
    public string ContentsSummary => pickMode == PackPickMode.KeepAll
        ? $"{TotalCards} card{(TotalCards == 1 ? "" : "s")}"
        : $"Pick {KeepCount} of {TotalCards}";

    public RarityWeightedPicker.Weights CustomWeights => new RarityWeightedPicker.Weights
    {
        common = commonWeight,
        uncommon = uncommonWeight,
        rare = rareWeight,
        legendary = legendaryWeight
    };

    /// <summary>
    /// Rolls this pack's cards: guaranteed first, then the random ones.
    /// shopPool/shopWeights/shopSkew come from ShopManager; shopSkew is ignored if useShopRarityBoost is off.
    /// </summary>
    public List<AdditiveData> Roll(List<AdditiveData> shopPool, RarityWeightedPicker.Weights shopWeights, float shopSkew)
    {
        var result = new List<AdditiveData>();
        if (guaranteed != null)
            foreach (var a in guaranteed)
                if (a != null) result.Add(a);

        int count = Mathf.Max(0, randomCount);
        if (count == 0) return result;

        var pool = randomPool != null && randomPool.Exists(a => a != null) ? randomPool : shopPool;
        var weights = useCustomWeights ? CustomWeights : shopWeights;
        float skew = useShopRarityBoost ? Mathf.Max(1f, shopSkew) : 1f;

        if (allowDuplicates)
        {
            for (int i = 0; i < count; i++)
                result.AddRange(RarityWeightedPicker.PickMany(pool, a => a.rarity, weights, skew, 1));
        }
        else
        {
            result.AddRange(RarityWeightedPicker.PickMany(pool, a => a.rarity, weights, skew, count));
        }
        return result;
    }
}
