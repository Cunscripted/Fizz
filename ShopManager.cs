using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Offers a weighted-random selection of additives at the end of a round.
/// The 'efficiency' passed in (0 = used all attempts, 1 = succeeded on the
/// first attempt) skews the odds toward rarer additives - this is the
/// "doing it in fewer attempts increases pick rate of better additives" hook.
/// skipStreak (see RoundManager.SkipStreak) adds an additional skew on top -
/// the "skip offers to bank better odds on a future one" hook, shared with
/// ModifierManager's syrup offers since they draw from the same streak.
/// </summary>
public class ShopManager : MonoBehaviour
{
    [Header("Full pool of obtainable additives")]
    public List<AdditiveData> additivePool = new List<AdditiveData>();
    public int offerCount = 4;

    [Header("Base weights (before efficiency/skip skew)")]
    public float commonWeight = 100f;
    public float uncommonWeight = 40f;
    public float rareWeight = 12f;
    public float legendaryWeight = 3f;

    [Tooltip("How hard efficiency pulls odds toward rarer tiers. 0 = no effect.")]
    public float efficiencySkewStrength = 3f;
    [Tooltip("How hard EACH shop skip this run (RoundManager.ShopSkips - permanent, never resets) pulls odds toward " +
             "rarer tiers, on top of the efficiency skew above. 0 = no effect.")]
    public float skipSkewPerStack = 0.75f;
    [Tooltip("How hard EACH skipped card deletion this run (the Skip button on the deck's choose-a-card-to-delete " +
             "screen, RoundManager.DeletionSkips - permanent, never resets) pulls odds toward rarer tiers. Meant " +
             "to be smaller than skipSkewPerStack - a slight bump. 0 = no effect.")]
    public float deletionSkipSkewPerStack = 0.25f;

    [Header("Skipping")]
    [Tooltip("Every this many shop skips (total, over the run) adds one more offer slot. 0 = never.")]
    public int skipsPerExtraOffer = 5;
    [Tooltip("Offer slots never go above this, however many skips.")]
    public int maxOfferCount = 8;

    [Header("Prices (coins)")]
    [Tooltip("Default price of an additive by rarity. An additive's own Shop Price Override (if 0 or more) wins.")]
    public int commonPrice = 3;
    public int uncommonPrice = 5;
    public int rarePrice = 8;
    public int legendaryPrice = 12;

    [Header("Packs")]
    [Tooltip("Packs that can show up in the shop's pack section.")]
    public List<AdditivePack> packPool = new List<AdditivePack>();
    [Tooltip("How many packs each shop visit offers (picked by each pack's Shop Weight, no repeats). 0 = no pack section.")]
    public int packOfferCount = 2;

    public event Action<List<AdditiveData>> OnOffersReady;

    /// <summary>What an additive costs in the shop.</summary>
    public int PriceOf(AdditiveData additive)
    {
        if (additive == null) return 0;
        if (additive.shopPriceOverride >= 0) return additive.shopPriceOverride;
        switch (additive.rarity)
        {
            case Rarity.Uncommon: return uncommonPrice;
            case Rarity.Rare: return rarePrice;
            case Rarity.Legendary: return legendaryPrice;
            default: return commonPrice;
        }
    }

    public RarityWeightedPicker.Weights BaseWeights => new RarityWeightedPicker.Weights
    {
        common = commonWeight,
        uncommon = uncommonWeight,
        rare = rareWeight,
        legendary = legendaryWeight
    };

    /// <summary>The rarity boost from a fast win and this run's skips (1 = none). Shared by offers and packs.</summary>
    public float SkewFor(float efficiency01, int shopSkips, int deletionSkips)
    {
        return 1f + Mathf.Clamp01(efficiency01) * efficiencySkewStrength
                  + Mathf.Max(0, shopSkips) * skipSkewPerStack
                  + Mathf.Max(0, deletionSkips) * deletionSkipSkewPerStack;
    }

    /// <summary>Picks this visit's packs, weighted by each pack's shopWeight, no repeats.</summary>
    public List<AdditivePack> GeneratePackOffers()
    {
        var pool = new List<AdditivePack>();
        if (packPool != null)
            foreach (var p in packPool)
                if (p != null && p.shopWeight > 0f && !pool.Contains(p)) pool.Add(p);

        var results = new List<AdditivePack>();
        for (int i = 0; i < packOfferCount && pool.Count > 0; i++)
        {
            float total = 0f;
            foreach (var p in pool) total += p.shopWeight;
            float roll = UnityEngine.Random.value * total;
            int picked = pool.Count - 1;
            for (int j = 0; j < pool.Count; j++)
            {
                roll -= pool[j].shopWeight;
                if (roll <= 0f) { picked = j; break; }
            }
            results.Add(pool[picked]);
            pool.RemoveAt(picked);
        }
        return results;
    }

    /// <summary>Rolls a pack's cards using this shop's pool, weights and the given rarity boost.</summary>
    public List<AdditiveData> RollPack(AdditivePack pack, float skew)
    {
        return pack != null ? pack.Roll(additivePool, BaseWeights, skew) : new List<AdditiveData>();
    }

    /// <summary>How many random offers the shop shows after this many total skips.</summary>
    public int OfferCountFor(int shopSkips)
    {
        int extra = skipsPerExtraOffer > 0 ? Mathf.Max(0, shopSkips) / skipsPerExtraOffer : 0;
        return Mathf.Min(Mathf.Max(offerCount, maxOfferCount), offerCount + extra);
    }

    /// <summary>
    /// shopSkips = total shops skipped this run (RoundManager.ShopSkips). Each one permanently skews odds
    /// further toward rarer tiers (skipSkewPerStack), and every skipsPerExtraOffer adds an offer slot.
    /// deletionSkips = card deletions skipped this run (RoundManager.DeletionSkips) - each adds a smaller,
    /// equally permanent rarity bump (deletionSkipSkewPerStack), but no extra offer slots.
    /// </summary>
    public List<AdditiveData> GenerateOffers(float efficiency01, int shopSkips = 0, int deletionSkips = 0)
    {
        float skew = SkewFor(efficiency01, shopSkips, deletionSkips);
        var results = RarityWeightedPicker.PickMany(additivePool, a => a.rarity, BaseWeights, skew, OfferCountFor(shopSkips));
        OnOffersReady?.Invoke(results);
        return results;
    }
}