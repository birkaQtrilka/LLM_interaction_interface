using System.Collections;
using System.Collections.Generic;
using UnityEngine;

[CreateAssetMenu(menuName = "Interactions/Use/Syringe Use")]
public class SyringeUse : UseInteractionProfile
{
    [Header("NPC Reach")]
    [SerializeField] private GrabProfile _reachProfile;
    [SerializeField] private GrabIKTimings _reachTimings;
    [SerializeField] private ReachTargetMode _reachTargetMode = ReachTargetMode.InteractionPoint;

    [Header("NPC Contact Fingers")]
    [Tooltip("Fingers clip played on the ItemUse layer as soon as the reach makes contact.")]
    [SerializeField] private AnimationClip _fingersClip;
    [SerializeField, Min(0.01f)] private float _fingersSpeed = 1f;

    [Header("Held Item (Syringe) Response")]
    [Tooltip("Trigger on the syringe's Response Animator fired at contact together with the fingers clip.")]
    [SerializeField] private string _heldItemTrigger = "Use";

    [Header("Target Response")]
    [Tooltip("Optional trigger on the target's Response Animator fired at contact. Empty = none.")]
    [SerializeField] private string _targetTrigger = "";

    public override IEnumerable<string> RequiredHeldTriggers
    {
        get { if (!string.IsNullOrWhiteSpace(_heldItemTrigger)) yield return _heldItemTrigger; }
    }

    public override IEnumerable<string> RequiredTargetTriggers
    {
        get { if (!string.IsNullOrWhiteSpace(_targetTrigger)) yield return _targetTrigger; }
    }

    public override string Validate()
    {
        if (_reachProfile == null || _reachTimings == null)
            return $"Use profile '{name}' needs a reach profile and timings.";
        if (_fingersClip == null || _fingersClip.length <= 0f)
            return $"Use profile '{name}' needs a non-empty fingers clip.";
        if (_fingersSpeed <= 0f || float.IsNaN(_fingersSpeed) || float.IsInfinity(_fingersSpeed))
            return $"Use profile '{name}' needs a positive finite speed for its fingers clip.";
        return null;
    }

    public override IEnumerator Perform(UseContext ctx)
    {
        // 1. Reach
        var reach = ctx.Npc.StartReach(_reachProfile, _reachTimings, _reachTargetMode, aimHeldObject: true);
        yield return reach.WaitStarted();
        yield return reach.WaitContact();

        if (!reach.Contacted || ctx.IsEnded)
            yield break;

        // 2. Contact: play NPC fingers animation + syringe (and optional target) animation together
        var fingers = ctx.Npc.StartClip(_fingersClip, _fingersSpeed, 1f);
        ctx.Held.Trigger(_heldItemTrigger);
        ctx.Target.Trigger(_targetTrigger);

        // 3. Retract & finish
        yield return reach.WaitDone();
        yield return fingers.WaitDone();
    }
}