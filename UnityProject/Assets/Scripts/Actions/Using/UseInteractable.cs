using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Serialization;

[DisallowMultipleComponent]
public class UseInteractable : MonoBehaviour
{
    [Header("As Target (When NPC uses this object directly or with a tool)")]
    [Tooltip("Used when targeted without a compatible held item. None means not usable by itself.")]
    [SerializeField] private UseInteractionProfile _standaloneProfile;

    [FormerlySerializedAs("_categories")]
    [Tooltip("Target categories this object belongs to (e.g. NPC, Door). Held tools accepting any of these can be used on this object.")]
    [SerializeField] private UseTargetCategory[] _targetCategories = new UseTargetCategory[0];

    [Tooltip("Optional IK interaction point. Defaults to a child GrabSpot, then the object root.")]
    [SerializeField] private Transform _interactionPoint;

    [Header("As Held Tool (When NPC holds this object and runs 'use')")]
    [Tooltip("Used when this object is held and used on a compatible target (or on itself if CanUseOnSelf is enabled).")]
    [SerializeField] private UseInteractionProfile _heldProfile;

    [Header("Object Animation Response")]
    [Tooltip("Explicit object Animator. Leave empty for targets with no animated response.")]
    [SerializeField] private Animator _responseAnimator;

    [Tooltip("Trigger parameter fired on Response Animator when this object is targeted (e.g. Use, UseLater).")]
    [SerializeField] private string _responseTrigger = "Use";

    [SerializeField] private UseTiming _responseTiming = UseTiming.Contact;

    public UseInteractionProfile StandaloneProfile => _standaloneProfile;
    public UseInteractionProfile HeldProfile => _heldProfile;
    public IReadOnlyList<UseTargetCategory> TargetCategories => _targetCategories;
    public Animator ResponseAnimator => _responseAnimator;
    public string ResponseTrigger => _responseTrigger;
    public UseTiming ResponseTiming => _responseTiming;
    public Transform InteractionPoint => _interactionPoint != null ? _interactionPoint : transform.FindDeep("GrabSpot") ?? transform;

    public bool HasCategory(UseTargetCategory category)
    {
        return category != null && _targetCategories != null && System.Array.IndexOf(_targetCategories, category) >= 0;
    }

    public static bool HasTrigger(Animator animator, string trigger)
    {
        if (animator == null || animator.runtimeAnimatorController == null || string.IsNullOrWhiteSpace(trigger))
            return false;

        int hash = Animator.StringToHash(trigger);
        foreach (var parameter in animator.parameters)
            if (parameter.nameHash == hash && parameter.type == AnimatorControllerParameterType.Trigger)
                return true;

        return false;
    }

    public void PlayResponse()
    {
        if (_responseAnimator == null || string.IsNullOrWhiteSpace(_responseTrigger)) return;
        if (!HasTrigger(_responseAnimator, _responseTrigger))
        {
            Debug.LogWarning($"Use response on '{name}' has no Trigger parameter '{_responseTrigger}'.", this);
            return;
        }
        _responseAnimator.ResetTrigger(_responseTrigger);
        _responseAnimator.SetTrigger(_responseTrigger);
    }

    public void PlayHeldResponse(UseInteractionProfile profile)
    {
        if (profile == null || !HasTrigger(_responseAnimator, profile.HeldItemTrigger)) return;
        _responseAnimator.ResetTrigger(profile.HeldItemTrigger);
        _responseAnimator.SetTrigger(profile.HeldItemTrigger);
    }
}