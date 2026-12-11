using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public enum UseTiming { Start, Contact }                 // only used by the built-in ClipUse / ReachUse
public enum ReachTargetMode { InteractionPoint, ClosestColliderPoint }

/// <summary>
/// Base class for use interactions. The matching rules are inspector data; the behavior is code in Perform.
/// Create one subclass per kind of interaction.
/// </summary>
public abstract class UseInteractionProfile : ScriptableObject
{
    [Header("Held Item Rules (only used when this is a Held Profile)")]
    [Tooltip("If enabled, this item can be used on itself while held in the NPC's hand.")]
    [SerializeField] private bool _canUseOnSelf;
    [Tooltip("Target categories this held item can be used on. Empty means no category matches (NOT any target).")]
    [SerializeField] private UseTargetCategory[] _acceptedCategories = new UseTargetCategory[0];
    [Tooltip("If enabled, a successful use leaves the held item on the target: it leaves the hand and is hidden.")]
    [SerializeField] private bool _consumesHeldItem;

    public bool CanUseOnSelf => _canUseOnSelf;
    public UseTargetCategory[] AcceptedCategories => _acceptedCategories;
    public bool ConsumesHeldItem => _consumesHeldItem;

    public bool HasHeldRulesConfigured =>
        _canUseOnSelf || (_acceptedCategories != null && _acceptedCategories.Length > 0) || _consumesHeldItem;

    /// <summary>Animator triggers the held item's Response Animator must have when this is used as a Held Profile.</summary>
    public virtual IEnumerable<string> RequiredHeldTriggers => System.Array.Empty<string>();

    /// <summary>Animator triggers the target's Response Animator must have. Checked on the target in the
    /// resolver (not for self-use) and on the owner of a Direct Use Profile in the inspector.</summary>
    public virtual IEnumerable<string> RequiredTargetTriggers => System.Array.Empty<string>();

    /// <summary>Returns an error message if the configuration is invalid, otherwise null.</summary>
    public virtual string Validate() => null;

    /// <summary>The interaction itself. The use is over when this returns. Call ctx.Fail(...) then 'yield break' to abort.</summary>
    public abstract IEnumerator Perform(UseContext ctx);
}

/// <summary>Shared helper for the built-in profiles.</summary>
internal static class StandardUseTriggers
{
    public static void Fire(UseContext ctx, UseTiming phase,
        string heldTrigger, UseTiming heldTiming, string targetTrigger, UseTiming targetTiming)
    {
        if (heldTiming == phase) ctx.Held.Trigger(heldTrigger);
        if (targetTiming == phase) ctx.Target.Trigger(targetTrigger);
    }
}