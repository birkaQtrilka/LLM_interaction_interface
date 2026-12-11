using System.Collections;
using System.Collections.Generic;
using UnityEngine;

[CreateAssetMenu(menuName = "Interactions/Use/Reach Use")]
public class ReachUse : UseInteractionProfile
{
    [Header("NPC Motion")]
    [SerializeField] private GrabProfile _reachProfile;
    [SerializeField] private GrabIKTimings _reachTimings;
    [SerializeField] private ReachTargetMode _reachTargetMode = ReachTargetMode.InteractionPoint;
    [Tooltip("Optional NPC clip played after the reach finishes (skipped in control mode).")]
    [SerializeField] private AnimationClip _postReachNpcClip;
    [Tooltip("Speed of the post-reach clip.")]
    [SerializeField, Min(0.01f)] private float _speed = 1f;

    [Header("Held Item Response")]
    [SerializeField] private string _heldItemTrigger = "Use";
    [SerializeField] private UseTiming _heldItemTiming = UseTiming.Start;

    [Header("Target Response")]
    [SerializeField] private string _targetTrigger = "";
    [SerializeField] private UseTiming _targetTiming = UseTiming.Contact;

    public override IEnumerable<string> RequiredHeldTriggers
    {
        get { if (!string.IsNullOrWhiteSpace(_heldItemTrigger)) yield return _heldItemTrigger; }
    }

    public override string Validate()
    {
        if (_reachProfile == null || _reachTimings == null)
            return $"Use profile '{name}' needs a reach profile and timings.";
        if (_postReachNpcClip != null && (_speed <= 0f || float.IsNaN(_speed) || float.IsInfinity(_speed)))
            return $"Use profile '{name}' needs a positive finite speed for its post-reach NPC clip.";
        return null;
    }

    public override IEnumerator Perform(UseContext ctx)
    {
        var reach = ctx.Npc.StartReach(_reachProfile, _reachTimings, _reachTargetMode);
        yield return reach.WaitStarted();
        StandardUseTriggers.Fire(ctx, UseTiming.Start, _heldItemTrigger, _heldItemTiming, _targetTrigger, _targetTiming);
        yield return reach.WaitContact();
        StandardUseTriggers.Fire(ctx, UseTiming.Contact, _heldItemTrigger, _heldItemTiming, _targetTrigger, _targetTiming);
        yield return reach.WaitDone();

        if (_postReachNpcClip != null)
            yield return ctx.Npc.StartClip(_postReachNpcClip, _speed, 1f).WaitDone();
    }
}