using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

/// <summary>
/// Runtime, per-playthrough wrapper around an AdditiveData template.
/// Modifiers and upgrades write their bonuses HERE, never onto the
/// ScriptableObject asset itself (writing to the SO would persist the
/// change in the editor across play sessions - a classic Unity gotcha).
/// One of these exists per additive the player owns for the run.
/// </summary>
[Serializable]
public class AdditiveInstance
{
    public AdditiveData template;

    // Runtime bonuses stacked on by modifiers/upgrades/other additives over a run.
    public float bonusPoints;
    public float bonusMult;
    public int bonusRetrigger;

    // Permanently increases how many random OTHER owned additives this instance's OWN
    // Buff* effect (BuffRandomAdditivePoints/Mult/Retrigger) targets each time it fires -
    // 0 means the default of 1. Written to by EffectType.BuffRandomBufferTargetCount
    // landing on this instance (see AmplifyRandomBuffer below); does nothing on an
    // instance whose effectType isn't one of the three Buff* types.
    public int extraBuffTargets;

    // Fractional carry-over toward the NEXT extraBuffTargets increment - lets a
    // BuffRandomBufferTargetCount additive with amount < 1 (e.g. 0.5) accumulate
    // partial progress across multiple fires instead of instantly granting a whole
    // extra target on the very first hit. See AmplifyRandomBuffer below for how this
    // is consumed. Always in [0, 1) between fires - a whole number is immediately
    // converted into extraBuffTargets the moment it's crossed, never left sitting here.
    public float buffTargetProgress;

    // Guards AddAdditiveToDeck's "only once" option.
    [NonSerialized] public bool hasAddedToDeck;

    // Guards deleteSelfAfterUse's "only once" option.
    [NonSerialized] public bool hasDeletedSelf;

    // Permanent drift from amountChangePerUse, accumulated over the run. Never applied
    // directly to template.amount (see class doc) - EffectiveAmount below is what every
    // effect actually reads instead of template.amount.
    public float amountGrowth;

    /// <summary>
    /// Timeless Seal: this specific card never adds popularity heat, and is never paid out below 1x by
    /// Stale/Overdone flavors (Trending still boosts it). Lives on the instance, not the template, so
    /// sealing one copy doesn't seal every copy. See PopularityManager.AddsHeat / GetEffectiveness.
    /// </summary>
    public bool hasTimelessSeal;

    /// <summary>Fired when a Timeless Seal is added to an instance mid-run, so any card showing it can show its seal icon right away.</summary>
    public static event Action<AdditiveInstance> OnTimelessSealAdded;

    public AdditiveInstance(AdditiveData template)
    {
        this.template = template;
        hasTimelessSeal = template != null && template.startsWithTimelessSeal;
    }

    public List<FlavorType> Flavors => template.flavors;
    public bool HasFlavor(FlavorType f) => template.HasFlavor(f);
    public string Name => template.additiveName;
    public int TotalRetriggers => template.baseRetriggerCount + bonusRetrigger;

    /// <summary>True if this instance has never been buffed/upgraded - no accumulated bonuses of any kind.</summary>
    public bool IsUnmodified => bonusPoints == 0f && bonusMult == 0f && bonusRetrigger == 0 &&
                                 extraBuffTargets == 0 && buffTargetProgress == 0f && !hasTimelessSeal;

    /// <summary>
    /// template.amount plus the accumulated amountGrowth - NOT floored at 0, so a card
    /// that keeps depreciating (negative amountChangePerUse) can go past 0 and end up
    /// genuinely negative, meaning it actively SUBTRACTS from the score instead of just
    /// contributing nothing once depleted. Every effect below reads THIS instead of
    /// template.amount, so the drift applies uniformly regardless of what the amount
    /// means for a given effect type (points, mult, x-mult, buff strength, etc), and
    /// works the same whether the card fires from the cup or passively from the belt.
    /// </summary>
    public float EffectiveAmount => template.amount + amountGrowth;

    /// <summary>True if this card's template has an extraXMult set (anything other than 1, or the 0 an old asset defaults to).</summary>
    public bool HasExtraXMult => template.extraXMult != 0f && !Mathf.Approximately(template.extraXMult, 1f);

    /// <summary>
    /// Applies this instance's effect once. context may be null for effect types
    /// that don't need it (FlatPoints/FlatMult/XMult/RetriggerSelf); it's required
    /// for anything that reaches outside this one card. emit, if provided, is called
    /// for every effect that actually contributes points/mult to this soda's score -
    /// used to drive floating score text and audio during scoring playback.
    ///
    /// bonusPoints/bonusMult are applied AFTER this card's own effect, unconditionally,
    /// regardless of this card's effectType - so a points-only card can still carry (and
    /// benefit from) a mult bonus from a BuffRandomAdditiveMult effect elsewhere, and vice
    /// versa. Any additive can accumulate bonuses of either kind, not just its own "native" one.
    ///
    /// deleteSelfAfterUse/amountChangePerUse are likewise applied AFTER the main
    /// switch, independent of effectType - optional downsides stackable on any card.
    ///
    /// isInCup distinguishes "actually mixed into the soda" from "just fired passively
    /// while sitting on the belt" (SodaScoringManager passes false for its belt-passive
    /// pass, true for the normal cup pass) - deleteSelfOnlyWhenInCup reads this to let a
    /// card self-destruct only when actually played, never just for sitting on the belt.
    /// </summary>
    public void ApplyEffect(ref double points, ref double mult, ScoringContext context, Action<ScoreEvent> emit = null, bool isInCup = true)
    {
        RectTransform anchor = context?.resolveCardRect?.Invoke(this) ?? context?.fallbackAnchor;
        void Emit(ScoreEvent.Kind kind, float amount)
        {
            if (Mathf.Approximately(amount, 0f)) return;
            emit?.Invoke(new ScoreEvent { kind = kind, amount = amount, anchor = anchor, sourceLabel = Name });
        }

        // Flavor popularity (see PopularityManager): trending flavors pay out MORE, overdone
        // flavors pay out LESS. Scales every points / +mult / xMult payout this card makes -
        // an xMult is scaled on its "extra" part only (x2 at 50% effectiveness becomes x1.5,
        // never below x1). Popups show the scaled numbers, so what you see is what you get.
        float effectiveness = context?.getEffectiveness != null ? context.getEffectiveness(this) : 1f;
        void GainPoints(ref double p, float amount)
        {
            amount *= effectiveness;
            p += amount;
            Emit(ScoreEvent.Kind.Points, amount);
        }
        void GainMult(ref double m, float amount)
        {
            amount *= effectiveness;
            m += amount;
            Emit(ScoreEvent.Kind.Mult, amount);
        }
        void GainXMult(ref double m, float multiplier)
        {
            multiplier = 1f + (multiplier - 1f) * effectiveness;
            // The raw running mult starts at 0 and scoring treats anything below 1 as 1, so floor it
            // at 1 first - otherwise an xMult played before any +mult multiplies 0 and does nothing.
            m = Math.Max(m, 1.0);
            m *= multiplier;
            Emit(ScoreEvent.Kind.XMult, multiplier);
        }

        switch (template.effectType)
        {
            case EffectType.FlatPoints:
                GainPoints(ref points, EffectiveAmount);
                break;
            case EffectType.FlatMult:
                GainMult(ref mult, EffectiveAmount);
                break;
            case EffectType.XMult:
                GainXMult(ref mult, EffectiveAmount);
                break;
            case EffectType.RetriggerSelf:
                if (template.retriggerPayload == RetriggerPayloadType.Mult)
                {
                    GainMult(ref mult, EffectiveAmount);
                }
                else
                {
                    GainPoints(ref points, EffectiveAmount);
                }
                break;

            case EffectType.BuffRandomAdditivePoints:
                BuffRandomOwned(context, BuffTarget.Points, anchor, emit);
                break;
            case EffectType.BuffRandomAdditiveMult:
                BuffRandomOwned(context, BuffTarget.Mult, anchor, emit);
                break;
            case EffectType.BuffRandomAdditiveRetrigger:
                BuffRandomOwned(context, BuffTarget.Retrigger, anchor, emit);
                break;
            case EffectType.BuffRandomBufferTargetCount:
                AmplifyRandomBuffer(context, anchor, emit);
                break;

            case EffectType.PointsPerFlavorOnBelt:
            {
                float p = EffectiveAmount * GetBeltFlavorCount(context);
                GainPoints(ref points, p);
                break;
            }
            case EffectType.MultPerFlavorOnBelt:
            {
                float m = EffectiveAmount * GetBeltFlavorCount(context);
                GainMult(ref mult, m);
                break;
            }
            case EffectType.XMultPerFlavorOnBelt:
            {
                int count = GetBeltFlavorCount(context);
                if (count > 0)
                {
                    float multiplier = Mathf.Pow(EffectiveAmount, count);
                    GainXMult(ref mult, multiplier);
                }
                break;
            }

            case EffectType.AddAdditiveToDeck:
                if (template.additiveToAdd != null && (!hasAddedToDeck || !template.addToDeckOnlyOnce))
                {
                    context?.addToDeck?.Invoke(template.additiveToAdd);
                    hasAddedToDeck = true;
                    // Bypasses the zero-amount filter in Emit() above - this has no
                    // numeric contribution, but still needs a sound/notification.
                    emit?.Invoke(new ScoreEvent { kind = ScoreEvent.Kind.AddedToDeck, amount = 0f, anchor = anchor, sourceLabel = Name, addedAdditive = template.additiveToAdd });
                }
                break;

            case EffectType.AddRandomAdditiveToDeck:
            {
                var pick = RandomAdditivePicker.Pick(template.randomAdditivePool, template.filterByFlavor,
                                                      template.randomFlavorFilter, context?.allAdditivesPool);
                if (pick != null)
                {
                    context?.addToDeck?.Invoke(pick);
                    emit?.Invoke(new ScoreEvent { kind = ScoreEvent.Kind.AddedToDeck, amount = 0f, anchor = anchor, sourceLabel = Name, addedAdditive = pick });
                }
                break;
            }

            case EffectType.AddRandomClawToDeck:
            {
                var claw = ClawPicker.Pick(template.clawPool, context?.ownedAdditives);
                if (claw != null)
                {
                    context?.addToDeck?.Invoke(claw);
                    emit?.Invoke(new ScoreEvent { kind = ScoreEvent.Kind.AddedToDeck, amount = 0f, anchor = anchor, sourceLabel = Name, addedAdditive = claw });
                }
                else
                {
                    // Makes the most common misconfigurations visible instead of the effect
                    // just quietly doing nothing every fire with no feedback anywhere - same
                    // reasoning as the combo AddAdditiveToDeck warning in SodaScoringManager.
                    string reason;
                    if (template.clawPool == null || template.clawPool.Count == 0)
                    {
                        reason = "clawPool is empty";
                    }
                    else if (template.clawPool.TrueForAll(e => e.additive == null || e.weight <= 0f))
                    {
                        reason = "every entry in clawPool has no additive assigned or a weight of 0 (a NEW entry " +
                                 "added via the list's own \"+\" button defaults to weight 1, but one added via the " +
                                 "plain Unity list/array \"Size\" field defaults to weight 0 - double check each " +
                                 "entry's weight)";
                    }
                    else
                    {
                        reason = "every usable (weight > 0) entry is set to Requires Owned Flavor, and none of " +
                                  "their Match Flavor values are owned yet - either own one, set an entry's Match " +
                                  "Flavor to something you already own, or switch an entry's Eligibility to " +
                                  "Always In Pool";
                    }
                    Debug.LogWarning($"[AdditiveInstance] '{Name}' fired AddRandomClawToDeck but added nothing: {reason}.");
                }
                break;
            }

            case EffectType.DeleteCreatorThenSelf:
                DeleteCreatorAndSelf(context, anchor, emit);
                break;

            case EffectType.DeleteRandomUnmodifiedFlavorThenSelf:
                DeleteRandomUnmodifiedAndSelf(context, anchor, emit);
                break;

            case EffectType.DeleteSpecificAdditiveThenSelf:
                DeleteSpecificAndSelf(context, anchor, emit);
                break;

            case EffectType.DeletePlayerChosenThenSelf:
                RequestPlayerChosenDeletion(context, anchor, emit);
                break;

            case EffectType.AddBeltSizePermanent:
            {
                int growth = Mathf.Max(1, Mathf.RoundToInt(EffectiveAmount));
                context?.addBeltSize?.Invoke(growth);
                emit?.Invoke(new ScoreEvent { kind = ScoreEvent.Kind.BeltSizeIncreased, amount = growth, anchor = anchor, sourceLabel = Name });
                break;
            }

            case EffectType.RetriggerAllOtherAdditives:
                RetriggerAllOthers(ref points, ref mult, context, anchor, emit, isInCup, onlyFlavors: null);
                break;

            case EffectType.RetriggerSelectedFlavors:
                // An empty list means nothing to retrigger - don't fall back to "everything".
                if (template.retriggerFlavors != null && template.retriggerFlavors.Count > 0)
                    RetriggerAllOthers(ref points, ref mult, context, anchor, emit, isInCup, template.retriggerFlavors);
                break;

            case EffectType.AddCupCapacityPermanent:
            {
                int growth = Mathf.Max(1, Mathf.RoundToInt(EffectiveAmount));
                context?.addCupCapacity?.Invoke(growth);
                // One event per slot, so the playback shows "Cup +1!" for each and the capacity
                // text ticks up one at a time instead of jumping by the whole amount.
                for (int i = 0; i < growth; i++)
                    emit?.Invoke(new ScoreEvent { kind = ScoreEvent.Kind.CupCapacityIncreased, amount = 1f, anchor = anchor, sourceLabel = Name });
                break;
            }

            case EffectType.ReduceHeatAtCost:
                ReduceHeatAtCost(ref points, ref mult, context, anchor, emit);
                break;

            case EffectType.ApplyTimelessSeal:
                ApplyTimelessSealToOthers(context, anchor, emit);
                break;

            case EffectType.ScaleWithBottle:
            {
                int count = GetBottleCount(context, isInCup);
                switch (template.bottlePayload)
                {
                    case BeltPassivePayloadType.Points:
                        GainPoints(ref points, EffectiveAmount * count);
                        break;
                    case BeltPassivePayloadType.Mult:
                        GainMult(ref mult, EffectiveAmount * count);
                        break;
                    case BeltPassivePayloadType.XMult:
                        if (count > 0) GainXMult(ref mult, Mathf.Pow(EffectiveAmount, count)); // 0 counted = no effect (x1)
                        break;
                }
                break;
            }

            case EffectType.PassiveOnBelt:
                switch (template.beltPassivePayload)
                {
                    case BeltPassivePayloadType.Points:
                        GainPoints(ref points, EffectiveAmount);
                        break;
                    case BeltPassivePayloadType.Mult:
                        GainMult(ref mult, EffectiveAmount);
                        break;
                    case BeltPassivePayloadType.XMult:
                        GainXMult(ref mult, EffectiveAmount);
                        break;
                }
                break;
        }

        // Optional extra payout (AdditiveData.extraPoints/extraMult/extraXMult) - lets any card
        // give a mix of points, +mult and xMult on top of its main effect, e.g. a FlatPoints
        // card that also gives +4 mult and x1.5. Points and +mult go here; the xMult is held
        // back until after the instance's buffs below so it multiplies those too.
        if (template.extraPoints != 0f)
        {
            GainPoints(ref points, template.extraPoints);
        }
        if (template.extraMult != 0f)
        {
            GainMult(ref mult, template.extraMult);
        }

        // Permanent cross-type bonuses, applied on top of whatever this card's own
        // effect just did - independent of effectType, so buffs of either kind always
        // do something even when they land on a card whose native effect is the other kind.
        if (bonusPoints != 0f)
        {
            GainPoints(ref points, bonusPoints);
        }
        if (bonusMult != 0f)
        {
            GainMult(ref mult, bonusMult);
        }

        if (HasExtraXMult)
        {
            // GainXMult floors the mult at 1 first, so this works even before any +mult.
            GainXMult(ref mult, template.extraXMult);
        }

        // Optional value drift, also independent of effectType - stack with whatever
        // this card's main effect (and any bonuses above) just did. Positive values grow
        // the card over time; negative values shrink it (and can push EffectiveAmount
        // below 0, at which point it starts actively subtracting from the score).
        // useSeparatePlayedAmountChange lets "played" and "belt-passive" drift at
        // different rates - e.g. deteriorating on the belt without that same
        // deterioration also biting once the card is actually mixed into the soda.
        float appliedChange = (template.useSeparatePlayedAmountChange && isInCup)
            ? template.amountChangeWhenPlayed
            : template.amountChangePerUse;
        if (appliedChange != 0f)
        {
            // BoostAmountGrowth syrups (flat addition / flip negative) - only for cards that already change.
            if (context?.modifyAmountChange != null) appliedChange = context.modifyAmountChange(this, appliedChange);
            amountGrowth += appliedChange;
        }

        if (template.deleteSelfAfterUse
            && (!template.deleteSelfOnlyWhenInCup || isInCup)
            && (!hasDeletedSelf || !template.deleteSelfOnlyOnce)
            && context?.removeFromDeck != null)
        {
            context.removeFromDeck.Invoke(this);
            hasDeletedSelf = true;
            emit?.Invoke(new ScoreEvent { kind = ScoreEvent.Kind.Deleted, amount = 0f, anchor = anchor, sourceLabel = Name });
        }
    }

    /// <summary>
    /// ScaleWithBottle's count: additives in the soda (optionally not counting this card), or empty
    /// slots left in it (capacity minus additives, never below 0).
    /// </summary>
    private int GetBottleCount(ScoringContext context, bool isInCup)
    {
        int inBottle = context?.cup?.Count ?? 0;
        if (template.bottleCountSource == BottleCountSource.EmptySlots)
            return Mathf.Max(0, (context?.cupCapacity ?? 0) - inBottle);

        bool selfInBottle = isInCup && context?.cup != null && context.cup.Contains(this);
        if (selfInBottle && !template.bottleCountIncludesSelf) inBottle--;
        return Mathf.Max(0, inBottle);
    }

    private int GetBeltFlavorCount(ScoringContext context)
    {
        if (context?.beltFlavorCounts == null || template.scalingFlavors == null) return 0;

        int total = 0;
        foreach (var flavor in template.scalingFlavors)
            if (context.beltFlavorCounts.TryGetValue(flavor, out int c)) total += c;
        return total;
    }

    /// <summary>
    /// EffectType.RetriggerAllOtherAdditives: every OTHER additive in the cup fires its
    /// effect again round(EffectiveAmount) times (minimum 1), in cup order, right now -
    /// on top of the fires it already gets (or will get) from its own normal scoring turn.
    /// Retriggers go through each additive's full ApplyEffect, so its own bonusPoints/
    /// bonusMult, value drift and downsides apply to every extra fire, exactly like a
    /// combo's RetriggerMatchingAdditives.
    ///
    /// Other RetriggerAllOtherAdditives cards are never retriggered by this (and one reached
    /// while context.retriggerAllDepth > 0 does nothing), so two of them in the same cup
    /// can't loop forever. Every event produced is flagged isRetrigger for the audio.
    /// </summary>
    private void RetriggerAllOthers(ref double points, ref double mult, ScoringContext context, RectTransform anchor,
                                    Action<ScoreEvent> emit, bool isInCup, List<FlavorType> onlyFlavors)
    {
        if (context?.cup == null || context.retriggerAllDepth > 0) return;

        var others = context.cup.Where(a => a != null && a != this && a.template != null &&
                                            !IsMassRetrigger(a) &&
                                            (onlyFlavors == null || onlyFlavors.Any(a.HasFlavor))).ToList();
        var beltTargets = BeltRetriggerTargets(context, onlyFlavors);
        if (others.Count == 0 && beltTargets.Count == 0) return;

        int times = Mathf.Max(1, Mathf.RoundToInt(EffectiveAmount));

        // Belt cards fire in their own pass after the cup is scored, so they can't be fired from here -
        // queue the extra fires instead, and SodaScoringManager's belt pass runs them.
        foreach (var b in beltTargets)
        {
            context.beltRetriggers.TryGetValue(b, out int queued);
            context.beltRetriggers[b] = queued + times;
        }
        // customLabel names the flavors for a Retrigger Selected Flavors card, e.g. "Retrigger Sour/Sweet" (null = "Retrigger All").
        string label = onlyFlavors != null ? "Retrigger " + string.Join("/", onlyFlavors.Distinct()) : null;
        emit?.Invoke(new ScoreEvent { kind = ScoreEvent.Kind.RetriggerAll, amount = times, anchor = anchor, sourceLabel = Name, customLabel = label });

        // Optional: cool every flavor's popularity heat first, so the retriggered cards pay out better.
        if (template.retriggerAllHeatReduction > 0f && context.reduceHeat != null)
        {
            context.reduceHeat(template.retriggerAllHeatReduction);
            emit?.Invoke(new ScoreEvent { kind = ScoreEvent.Kind.HeatReduced, amount = template.retriggerAllHeatReduction, anchor = anchor, sourceLabel = Name });
        }

        Action<ScoreEvent> retriggerEmit = emit == null ? null : ev =>
        {
            ev.isRetrigger = true;
            emit(ev);
        };

        context.retriggerAllDepth++;
        try
        {
            foreach (var other in others)
                for (int i = 0; i < times; i++)
                    other.ApplyEffect(ref points, ref mult, context, retriggerEmit, isInCup);
        }
        finally
        {
            context.retriggerAllDepth--;
        }
    }

    /// <summary>
    /// EffectType.ReduceHeatAtCost: cools popularity heat by template.heatReduction - every
    /// flavor, or only template.heatTargetFlavor if heatOnlyOneFlavor is on - and pays for it
    /// by removing EffectiveAmount from the soda's points or mult (template.heatCostType).
    ///
    /// The cost is NOT scaled by popularity (it's a price, not a payout), and it can't push
    /// points or mult below 0 - a soda that has nothing to pay with yet just loses what it has.
    /// The heat is cut immediately, so cards scored AFTER this one in the cup already pay out
    /// at the cooler popularity.
    /// </summary>
    private void ReduceHeatAtCost(ref double points, ref double mult, ScoringContext context, RectTransform anchor,
                                  Action<ScoreEvent> emit)
    {
        float fraction = Mathf.Clamp01(template.heatReduction);
        if (fraction <= 0f) return;

        // Pay the cost first, so the popup order reads "-20, Heat -50%!".
        float cost = Mathf.Max(0f, EffectiveAmount);
        if (cost > 0f)
        {
            if (template.heatCostType == HeatCostType.Mult)
            {
                double paid = Math.Min(cost, Math.Max(0.0, mult));
                mult -= paid;
                if (paid > 0.0) emit?.Invoke(new ScoreEvent { kind = ScoreEvent.Kind.Mult, amount = -(float)paid, anchor = anchor, sourceLabel = Name });
            }
            else
            {
                double paid = Math.Min(cost, Math.Max(0.0, points));
                points -= paid;
                if (paid > 0.0) emit?.Invoke(new ScoreEvent { kind = ScoreEvent.Kind.Points, amount = -(float)paid, anchor = anchor, sourceLabel = Name });
            }
        }

        if (template.heatOnlyOneFlavor)
        {
            if (context?.reduceFlavorHeat == null) return;
            context.reduceFlavorHeat(template.heatTargetFlavor, fraction);
        }
        else
        {
            if (context?.reduceHeat == null) return;
            context.reduceHeat(fraction);
        }
        emit?.Invoke(new ScoreEvent { kind = ScoreEvent.Kind.HeatReduced, amount = fraction, anchor = anchor, sourceLabel = Name });
    }

    /// <summary>
    /// Retrigger All and Retrigger Selected Flavors cards never retrigger each other (and do nothing
    /// while another one is mid-pass), so two of them in the same cup can't loop forever.
    /// </summary>
    /// <summary>
    /// Flavors whose PassiveOnBelt cards a Retrigger Selected Flavors card also retriggers ON THE BELT
    /// (when that flavor is one of its selected flavors). Add more flavors here to give them the same rule.
    /// </summary>
    public static readonly FlavorType[] BeltRetriggerFlavors = { FlavorType.Aftertaste };

    /// <summary>Belt cards a Retrigger Selected Flavors pass should also refire (empty for Retrigger All).</summary>
    private static List<AdditiveInstance> BeltRetriggerTargets(ScoringContext context, List<FlavorType> onlyFlavors)
    {
        var none = new List<AdditiveInstance>();
        if (onlyFlavors == null || context?.beltInstances == null) return none;

        var flavors = BeltRetriggerFlavors.Where(onlyFlavors.Contains).ToList();
        if (flavors.Count == 0) return none;

        return context.beltInstances.Where(b => b?.template != null &&
                                                b.template.effectType == EffectType.PassiveOnBelt &&
                                                flavors.Any(b.HasFlavor)).ToList();
    }

    private static bool IsMassRetrigger(AdditiveInstance a) =>
        a.template.effectType == EffectType.RetriggerAllOtherAdditives ||
        a.template.effectType == EffectType.RetriggerSelectedFlavors;

    /// <summary>
    /// EffectType.ApplyTimelessSeal: seals round(EffectiveAmount) (min 1) random OTHER owned additives that
    /// aren't sealed yet - optionally only ones with a flavor in template.sealFlavorFilter. Waste additives are
    /// never sealed (same rule as buffs). Does nothing that fire if there's nothing eligible.
    /// </summary>
    private void ApplyTimelessSealToOthers(ScoringContext context, RectTransform anchor, Action<ScoreEvent> emit)
    {
        if (context?.ownedAdditives == null) return;

        var filter = template.sealFlavorFilter;
        bool useFilter = filter != null && filter.Count > 0;
        var candidates = context.ownedAdditives
            .Where(a => a != this && a?.template != null && !a.hasTimelessSeal && CanBeBuffed(a) &&
                        (!useFilter || filter.Any(a.HasFlavor)))
            .ToList();
        if (candidates.Count == 0) return;

        int count = Mathf.Clamp(Mathf.RoundToInt(EffectiveAmount), 1, candidates.Count);
        foreach (var target in candidates.OrderBy(_ => UnityEngine.Random.value).Take(count))
        {
            target.hasTimelessSeal = true;
            OnTimelessSealAdded?.Invoke(target);
            emit?.Invoke(new ScoreEvent { kind = ScoreEvent.Kind.Upgrade, amount = 0f, anchor = anchor, sourceLabel = Name,
                                          customLabel = $"Timeless Seal: {target.Name}" });
        }
    }

    private enum BuffTarget { Points, Mult, Retrigger }

    /// <summary>
    /// Waste-flavored additives are exempt from ever being a buff target - excluded from
    /// every random-buff selection below (BuffRandomOwned's points/mult/retrigger targets
    /// AND AmplifyRandomBuffer's buffer-to-amplify target), no matter how few other
    /// candidates are owned. An all-Waste (or Waste-plus-self) collection just makes the
    /// buff effect a no-op for that fire instead of landing on a Waste additive anyway.
    /// </summary>
    private static bool CanBeBuffed(AdditiveInstance a) => a != null && !a.HasFlavor(FlavorType.Waste);

    private bool MatchesBuffFilter(AdditiveInstance a)
    {
        var filter = template.buffFlavorFilter;
        return filter == null || filter.Count == 0 || filter.Any(a.HasFlavor);
    }

    private void BuffRandomOwned(ScoringContext context, BuffTarget targetKind, RectTransform anchor, Action<ScoreEvent> emit)
    {
        if (context?.ownedAdditives == null || context.ownedAdditives.Count == 0) return;

        // Prefer buffing a different additive than this one; fall back to self only if
        // this is the only eligible (non-Waste) additive the player owns.
        var others = context.ownedAdditives
        .Where(a => a != this && CanBeBuffed(a) && MatchesBuffFilter(a)).ToList();
        var candidates = others.Count > 0 
            ? others 
            : (CanBeBuffed(this) && MatchesBuffFilter(this) ? new List<AdditiveInstance> { this } : null);
        if (candidates == null || candidates.Count == 0) return;

        // Normally buffs exactly 1 target - extraBuffTargets (permanently added by
        // EffectType.BuffRandomBufferTargetCount landing on THIS instance, see
        // AmplifyRandomBuffer below) raises that count, e.g. 1 -> 2 additives buffed
        // per fire. Clamped to how many candidates actually exist and picked without
        // repeats, so a small owned collection never buffs the same additive twice
        // in one fire just because extraBuffTargets is high.
        int targetCount = Mathf.Clamp(1 + extraBuffTargets, 1, candidates.Count);
        var targets = candidates.OrderBy(_ => UnityEngine.Random.value).Take(targetCount);

        foreach (var target in targets)
        {
            switch (targetKind)
            {
                case BuffTarget.Points:
                    target.bonusPoints += EffectiveAmount;
                    break;
                case BuffTarget.Mult:
                    target.bonusMult += EffectiveAmount;
                    break;
                case BuffTarget.Retrigger:
                    target.bonusRetrigger += Mathf.Max(1, Mathf.RoundToInt(EffectiveAmount));
                    break;
            }

            emit?.Invoke(new ScoreEvent { kind = ScoreEvent.Kind.Buff, amount = EffectiveAmount, anchor = anchor, sourceLabel = Name });
        }

        // Optional companion effect: this permanent-scaling card can ALSO create an
        // additive after use, reusing the same Add/Add-Random fields as the dedicated
        // add-to-deck effect types rather than needing a separate set of fields.
        // Gated behind createAdditiveChance - at 1 (default) this always happens, same
        // as before that field existed; lower values make it a probabilistic bonus.
        if (template.alsoCreateAdditiveAfterUse && UnityEngine.Random.value < template.createAdditiveChance)
        {
            var created = template.createRandomAdditive
                ? RandomAdditivePicker.Pick(template.randomAdditivePool, template.filterByFlavor,
                                             template.randomFlavorFilter, context.allAdditivesPool)
                : template.additiveToAdd;

            if (created != null)
            {
                context.addToDeck?.Invoke(created);
                emit?.Invoke(new ScoreEvent { kind = ScoreEvent.Kind.AddedToDeck, amount = 0f, anchor = anchor, sourceLabel = Name, addedAdditive = created });
            }
        }
    }

    /// <summary>True for the three effect types BuffRandomBufferTargetCount is allowed to amplify.</summary>
    private static bool IsBuffer(AdditiveInstance a) =>
        a?.template != null &&
        (a.template.effectType == EffectType.BuffRandomAdditivePoints ||
         a.template.effectType == EffectType.BuffRandomAdditiveMult ||
         a.template.effectType == EffectType.BuffRandomAdditiveRetrigger);

    /// <summary>
    /// EffectType.BuffRandomBufferTargetCount: finds a random owned additive that is
    /// itself a "buffer" (BuffRandomAdditivePoints/Mult/Retrigger) and permanently
    /// increases how many additives IT buffs each time it fires, via extraBuffTargets
    /// (read by BuffRandomOwned above). Prefers a different buffer than this one; falls
    /// back to amplifying itself only if this additive is ALSO a buffer and no other
    /// buffer is owned. If no eligible buffer exists at all, this is a silent no-op for
    /// this fire - same as the other "no eligible target" effects elsewhere in this file.
    ///
    /// EffectiveAmount is NOT rounded up to a minimum of 1 here (unlike the retrigger
    /// buff, say) - an amount below 1 instead accumulates as fractional progress on the
    /// TARGET's buffTargetProgress across repeated fires, only converting into an actual
    /// extraBuffTargets increment once that progress crosses a whole number. E.g. 0.5
    /// amount needs 2 fires landing on the same target to grant +1 extra target, 0.33
    /// needs 3, 1.5 grants +1 immediately and leaves 0.5 progress toward the next, etc.
    /// An amount of 1+ behaves exactly as before (always grants at least +1 the same fire).
    /// </summary>
    private void AmplifyRandomBuffer(ScoringContext context, RectTransform anchor, Action<ScoreEvent> emit)
    {
        if (context?.ownedAdditives == null || context.ownedAdditives.Count == 0) return;

        var otherBuffers = context.ownedAdditives.Where(a => a != this && IsBuffer(a) && CanBeBuffed(a)).ToList();
        List<AdditiveInstance> candidates = otherBuffers.Count > 0
            ? otherBuffers
            : (IsBuffer(this) && CanBeBuffed(this) ? new List<AdditiveInstance> { this } : null);

        if (candidates == null || candidates.Count == 0) return;

        var target = candidates[UnityEngine.Random.Range(0, candidates.Count)];

        target.buffTargetProgress += Mathf.Max(0f, EffectiveAmount);
        int wholeTargetsGained = Mathf.FloorToInt(target.buffTargetProgress);

        if (wholeTargetsGained <= 0)
        {
            // Progress accumulated (e.g. 0.5 -> 0.5) but not enough yet to grant a whole
            // extra target this fire - no score event, matching the silent-no-op
            // convention used elsewhere for a fire that changes nothing observable.
            return;
        }

        target.buffTargetProgress -= wholeTargetsGained; // keep only the leftover fractional carry (always lands back in [0, 1))
        target.extraBuffTargets += wholeTargetsGained;

        emit?.Invoke(new ScoreEvent { kind = ScoreEvent.Kind.Buff, amount = wholeTargetsGained, anchor = anchor, sourceLabel = Name });
    }

    /// <summary>
    /// Finds an owned additive whose AddAdditiveToDeck effect creates cards of
    /// template.targetCreatorFlavor, removes it from the owned collection, then
    /// removes this additive too. If no matching "creator" is found, only this
    /// additive deletes itself (nothing to remove alongside it).
    /// </summary>
    private void DeleteCreatorAndSelf(ScoringContext context, RectTransform anchor, Action<ScoreEvent> emit)
    {
        if (context?.ownedAdditives == null || context.removeFromDeck == null) return;

        var creator = context.ownedAdditives.FirstOrDefault(a =>
            a != this &&
            a.template != null &&
            a.template.effectType == EffectType.AddAdditiveToDeck &&
            a.template.additiveToAdd != null &&
            a.template.additiveToAdd.HasFlavor(template.targetCreatorFlavor));

        if (creator != null)
        {
            context.removeFromDeck.Invoke(creator);
            emit?.Invoke(new ScoreEvent { kind = ScoreEvent.Kind.Deleted, amount = 0f, anchor = anchor, sourceLabel = creator.Name });
        }

        context.removeFromDeck.Invoke(this);
        emit?.Invoke(new ScoreEvent { kind = ScoreEvent.Kind.Deleted, amount = 0f, anchor = anchor, sourceLabel = Name });
    }

    /// <summary>
    /// Picks a random unmodified (IsUnmodified) owned additive matching
    /// template.deleteFilterMode - any flavor, a specific flavor, additives with
    /// NO flavor of their own, or a curated pool - removes it, then removes this
    /// additive too. If nothing eligible is found, only this additive deletes itself.
    /// </summary>
    private void DeleteRandomUnmodifiedAndSelf(ScoringContext context, RectTransform anchor, Action<ScoreEvent> emit)
    {
        if (context?.ownedAdditives == null || context.removeFromDeck == null) return;

        IEnumerable<AdditiveInstance> candidates = context.ownedAdditives.Where(a => a != this && a.IsUnmodified);

        switch (template.deleteFilterMode)
        {
            case DeleteFilterMode.SpecificFlavor:
                candidates = candidates.Where(a => a.HasFlavor(template.targetDeleteFlavor));
                break;
            case DeleteFilterMode.NoFlavor:
                candidates = candidates.Where(a => a.Flavors == null || a.Flavors.Count == 0);
                break;
            case DeleteFilterMode.FromPool:
                var pool = template.deletePool != null ? new HashSet<AdditiveData>(template.deletePool) : null;
                candidates = candidates.Where(a => pool != null && pool.Contains(a.template));
                break;
            // AnyFlavor: no extra filter beyond "unmodified and not this card".
        }

        var candidateList = candidates.ToList();

        if (candidateList.Count > 0)
        {
            var target = PickWeightedByCreatorPriority(candidateList);
            context.removeFromDeck.Invoke(target);
            emit?.Invoke(new ScoreEvent { kind = ScoreEvent.Kind.Deleted, amount = 0f, anchor = anchor, sourceLabel = target.Name });
        }

        context.removeFromDeck.Invoke(this);
        emit?.Invoke(new ScoreEvent { kind = ScoreEvent.Kind.Deleted, amount = 0f, anchor = anchor, sourceLabel = Name });
    }

    private static bool CreatesOtherAdditives(AdditiveInstance a) =>
        a.template != null && (a.template.effectType == EffectType.AddAdditiveToDeck || a.template.effectType == EffectType.AddRandomAdditiveToDeck);

    /// <summary>
    /// Weighted (not exclusive) random pick: candidates that themselves create other
    /// additives (AddAdditiveToDeck/AddRandomAdditiveToDeck) are template.creatorPriorityWeight
    /// times more likely to be chosen than a normal candidate, but every eligible candidate
    /// keeps a real (if smaller) chance - this is a "claw" prioritizing creators heavily
    /// without ever fully ruling out anything else.
    /// </summary>
    private AdditiveInstance PickWeightedByCreatorPriority(List<AdditiveInstance> candidates)
    {
        float weightPerCreator = Mathf.Max(0.01f, template.creatorPriorityWeight);
        float totalWeight = 0f;
        var weights = new float[candidates.Count];

        for (int i = 0; i < candidates.Count; i++)
        {
            weights[i] = CreatesOtherAdditives(candidates[i]) ? weightPerCreator : 1f;
            totalWeight += weights[i];
        }

        float roll = UnityEngine.Random.value * totalWeight;
        float cumulative = 0f;
        for (int i = 0; i < candidates.Count; i++)
        {
            cumulative += weights[i];
            if (roll <= cumulative) return candidates[i];
        }
        return candidates[candidates.Count - 1];
    }

    /// <summary>
    /// Removes one owned additive matching template.additiveToDelete's template exactly
    /// (any flavor, buffed or not), then removes this additive too. If you don't own a
    /// match, only this additive deletes itself.
    /// </summary>
    private void DeleteSpecificAndSelf(ScoringContext context, RectTransform anchor, Action<ScoreEvent> emit)
    {
        if (context?.ownedAdditives == null || context.removeFromDeck == null) return;

        if (template.additiveToDelete != null)
        {
            var match = context.ownedAdditives.FirstOrDefault(a => a != this && a.template == template.additiveToDelete);
            if (match != null)
            {
                context.removeFromDeck.Invoke(match);
                emit?.Invoke(new ScoreEvent { kind = ScoreEvent.Kind.Deleted, amount = 0f, anchor = anchor, sourceLabel = match.Name });
            }
        }

        context.removeFromDeck.Invoke(this);
        emit?.Invoke(new ScoreEvent { kind = ScoreEvent.Kind.Deleted, amount = 0f, anchor = anchor, sourceLabel = Name });
    }

    /// <summary>
    /// Doesn't pick a deletion target itself like the other Delete*ThenSelf variants -
    /// instead asks context.requestPlayerDeletion to queue a PLAYER-chosen deletion,
    /// resolved later (once scoring and its playback finish) via
    /// DeckStatsPanel.ShowForDeletion - see RoundManager's pending-deletion queue. This
    /// additive still deletes ITSELF immediately, synchronously, exactly like the other
    /// Delete*ThenSelf variants; only the separate, additional deletion is deferred to
    /// let the player choose. If context.requestPlayerDeletion isn't wired, only this
    /// additive deletes itself - same "nothing else happens" fallback as the others when
    /// there's nothing eligible/available.
    /// </summary>
    private void RequestPlayerChosenDeletion(ScoringContext context, RectTransform anchor, Action<ScoreEvent> emit)
    {
        if (context?.removeFromDeck == null) return;

        context.requestPlayerDeletion?.Invoke(this);

        context.removeFromDeck.Invoke(this);
        emit?.Invoke(new ScoreEvent { kind = ScoreEvent.Kind.Deleted, amount = 0f, anchor = anchor, sourceLabel = Name });
    }
}