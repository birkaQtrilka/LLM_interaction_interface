using System.Collections;
using System.Collections.Generic;
using UnityEngine;

[CreateAssetMenu(menuName = "Interactions/Use/Tray Use")]
public class TrayUse : UseInteractionProfile
{
    [Header("Facing")]
    [Tooltip("Maximum angle (degrees) the target NPC may be off-axis before turning to face the user NPC.")]
    [SerializeField, Range(0f, 45f)] private float _maxTurnAngle = 10f;

    [Header("NPC Motion")]
    [SerializeField] private AnimationClip _npcClip;
    [SerializeField, Min(0.01f)] private float _speed = 1f;
    [Tooltip("Normalized time in the clip at which the use 'makes contact'.")]
    [SerializeField, Range(0f, 1f)] private float _contactTime = 0.5f;

    [Header("Held Item Response")]
    [Tooltip("Optional trigger on the tray's Response Animator. Empty = none.")]
    [SerializeField] private string _heldItemTrigger = "";
    [SerializeField] private UseTiming _heldItemTiming = UseTiming.Start;

    [Header("Target Response")]
    [Tooltip("Optional trigger on the target NPC's Response Animator. Empty = none.")]
    [SerializeField] private string _targetTrigger = "";
    [SerializeField] private UseTiming _targetTiming = UseTiming.Contact;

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
        if (CanUseOnSelf)
            return $"Use profile '{name}' can only be used on other NPCs (disable Can Use On Self).";
        if (_npcClip == null || _npcClip.length <= 0f)
            return $"Use profile '{name}' needs a non-empty NPC clip.";
        if (_speed <= 0f || float.IsNaN(_speed) || float.IsInfinity(_speed))
            return $"Use profile '{name}' needs a positive finite speed.";
        return null;
    }

    public override IEnumerator Perform(UseContext ctx)
    {
        if (ctx.IsSelfUse || ctx.Target.Transform == null)
        {
            ctx.Fail("TrayUse requires another NPC as target.");
            yield break;
        }

        NPC targetNpc = ctx.Target.Transform.GetComponentInParent<NPC>();
        if (targetNpc == null || targetNpc == ctx.Npc.Npc)
        {
            ctx.Fail($"TrayUse target '{ctx.Target.Name}' is not another NPC.");
            yield break;
        }

        // Turn the target NPC toward the NPC using the tray before starting the animation
        yield return MovementActions.EnsureFacing(targetNpc, ctx.Npc.Npc.transform.position, _maxTurnAngle);

        if (ctx.IsEnded || targetNpc == null)
            yield break;

        // Target NPC looks at the tray while it is presented. Runs on the target so it ends on its own even if the use is cancelled
        Transform tray = ctx.Held.Exists ? ctx.Held.Transform : ctx.Npc.Npc.Head;
        targetNpc.StartCoroutine(LookFor(targetNpc, tray, _npcClip.length / _speed));

        var motion = ctx.Npc.StartClip(_npcClip, _speed, _contactTime);
        yield return motion.WaitStarted();
        StandardUseTriggers.Fire(ctx, UseTiming.Start, _heldItemTrigger, _heldItemTiming, _targetTrigger, _targetTiming);
        yield return motion.WaitContact();
        StandardUseTriggers.Fire(ctx, UseTiming.Contact, _heldItemTrigger, _heldItemTiming, _targetTrigger, _targetTiming);
        yield return motion.WaitDone();
    }

    static IEnumerator LookFor(NPC npc, Transform target, float seconds)
    {
        LookHandle handle = npc.Look.Request(() => target.position);
        yield return new WaitForSeconds(seconds);
        npc.Look.Release(handle, npc.LookProfile.GrabLinger); // short linger so the head does not snap back
    }
}