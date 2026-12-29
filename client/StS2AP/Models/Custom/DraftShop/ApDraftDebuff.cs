using Godot;

namespace StS2AP.Models;

public enum DraftDebuffTier
{
    Curse,
    Mild,
    Medium,
    Harsh,
}

public abstract class ApDraftDebuff : ApDraftRelic
{
    public sealed override Color IconTint => IApTintedRelic.DebuffTint;

    public abstract DraftDebuffTier Tier { get; }

    /// <summary>
    /// Matching <c>ModifierModel</c> type for debuffs whose <c>run_modifiers</c> counterpart is a
    /// run modifier rather than this relic, so the shop does not offer a duplicate drawback.
    /// </summary>
    public virtual Type? RunModifierType => null;
}
