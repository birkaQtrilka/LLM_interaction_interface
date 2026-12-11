using System.Collections.Generic;
using UnityEngine;

public readonly struct ResolvedUseInteraction
{
    public readonly Transform Target;
    public readonly Transform HeldObject;
    public readonly UseInteractable TargetInteraction;
    public readonly UseInteractable HeldInteraction;
    public readonly UseInteractionProfile Profile;
    public bool UsesHeldItem => HeldInteraction != null;

    public ResolvedUseInteraction(Transform target, Transform heldObject, UseInteractable targetInteraction,
        UseInteractable heldInteraction, UseInteractionProfile profile)
    {
        Target = target;
        HeldObject = heldObject;
        TargetInteraction = targetInteraction;
        HeldInteraction = heldInteraction;
        Profile = profile;
    }
}

public static class UseInteractionResolver
{
    public static bool HasStandaloneUse(Transform target)
    {
        var interaction = target != null ? target.GetComponent<UseInteractable>() : null;
        return interaction != null && interaction.StandaloneProfile != null;
    }

    public static List<Transform> GetUsableTargets(Transform heldObject)
    {
        var result = new List<Transform>();
        var held = heldObject != null ? heldObject.GetComponent<UseInteractable>() : null;
        if (held == null || held.HeldProfile == null) return result;

        if (held.HeldProfile.CanUseOnSelf)
            result.Add(held.transform);

        foreach (var candidate in Object.FindObjectsByType<UseInteractable>())
        {
            if (candidate != null && !result.Contains(candidate.transform) && CanUseHeldOn(held, candidate.transform))
                result.Add(candidate.transform);
        }
        return result;
    }

    public static bool CanUseHeldOn(UseInteractable held, Transform target)
    {
        if (held == null || held.HeldProfile == null || target == null) return false;
        if (held.transform == target) return held.HeldProfile.CanUseOnSelf;

        var targetInteraction = target.GetComponent<UseInteractable>();
        if (targetInteraction == null || held.HeldProfile.AcceptedCategories == null) return false;

        foreach (var category in held.HeldProfile.AcceptedCategories)
            if (targetInteraction.HasCategory(category)) return true;

        return false;
    }

    /// <summary>First trigger from the list that the animator does not have, or null if none is missing.</summary>
    public static string FindMissingTrigger(Animator animator, IEnumerable<string> required)
    {
        if (required == null) return null;
        foreach (var trigger in required)
        {
            if (string.IsNullOrWhiteSpace(trigger)) continue;
            if (!UseInteractable.HasTrigger(animator, trigger)) return trigger;
        }
        return null;
    }

    public static string Resolve(Transform target, Transform heldObject, out ResolvedUseInteraction interaction)
    {
        interaction = default;
        if (target == null) return "Use target no longer exists.";

        var targetInteraction = target.GetComponent<UseInteractable>();
        var heldInteraction = heldObject != null ? heldObject.GetComponent<UseInteractable>() : null;

        if (CanUseHeldOn(heldInteraction, target))
        {
            var profile = heldInteraction.HeldProfile;
            string error = profile.Validate();
            if (error != null) return error;

            string missing = FindMissingTrigger(heldInteraction.ResponseAnimator, profile.RequiredHeldTriggers);
            if (missing != null)
                return $"Held item '{heldObject.name}' needs a Response Animator with Trigger '{missing}'.";

            bool isSelfUse = target == heldObject;
            if (!isSelfUse)
            {
                missing = FindMissingTrigger(targetInteraction != null ? targetInteraction.ResponseAnimator : null,
                    profile.RequiredTargetTriggers);
                if (missing != null)
                    return $"Target '{target.name}' needs a Response Animator with Trigger '{missing}'.";
            }

            interaction = new ResolvedUseInteraction(
                target,
                heldObject,
                isSelfUse ? null : targetInteraction,
                heldInteraction,
                profile);
            return null;
        }

        if (targetInteraction != null && targetInteraction.StandaloneProfile != null)
        {
            var profile = targetInteraction.StandaloneProfile;
            string error = profile.Validate();
            if (error != null) return error;

            string missing = FindMissingTrigger(targetInteraction.ResponseAnimator, profile.RequiredTargetTriggers);
            if (missing != null)
                return $"Target '{target.name}' needs a Response Animator with Trigger '{missing}'.";

            interaction = new ResolvedUseInteraction(target, heldObject, targetInteraction, null, profile);
            return null;
        }

        return heldObject != null
            ? $"'{heldObject.name}' cannot be used on '{target.name}', and the target has no standalone use profile."
            : $"'{target.name}' has no standalone use profile.";
    }
}