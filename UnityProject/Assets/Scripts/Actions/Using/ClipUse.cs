using System.Collections;
using System.Collections.Generic;
using UnityEngine;

[CreateAssetMenu(menuName = "Interactions/Use/Clip Use")]
public class ClipUse : UseInteractionProfile
{
    [Header("NPC Motion")]
    [SerializeField] private AnimationClip _npcClip;
    [SerializeField, Min(0.01f)] private float _speed = 1f;
    [Tooltip("Normalized time in the clip at which the use 'makes contact'.")]
    [SerializeField, Range(0f, 1f)] private float _contactTime = 0.5f;

    [Header("Held Item Response")]
    [Tooltip("Trigger on the held item's Response Animator. Empty = none.")]
    [SerializeField] private string _heldItemTrigger = "Use";
    [SerializeField] private UseTiming _heldItemTiming = UseTiming.Start;

    [Header("Target Response")]
    [Tooltip("Trigger on the target's Response Animator. Empty = none. Silently skipped if the target has no animator.")]
    [SerializeField] private string _targetTrigger = "";
    [SerializeField] private UseTiming _targetTiming = UseTiming.Contact;

    public override IEnumerable<string> RequiredHeldTriggers
    {
        get { if (!string.IsNullOrWhiteSpace(_heldItemTrigger)) yield return _heldItemTrigger; }
    }

    public override string Validate()
    {
        if (_npcClip == null || _npcClip.length <= 0f)
            return $"Use profile '{name}' needs a non-empty NPC clip.";
        if (_speed <= 0f || float.IsNaN(_speed) || float.IsInfinity(_speed))
            return $"Use profile '{name}' needs a positive finite speed.";
        return null;
    }

    public override IEnumerator Perform(UseContext ctx)
    {
        var motion = ctx.Npc.StartClip(_npcClip, _speed, _contactTime);
        yield return motion.WaitStarted();
        StandardUseTriggers.Fire(ctx, UseTiming.Start, _heldItemTrigger, _heldItemTiming, _targetTrigger, _targetTiming);
        yield return motion.WaitContact();
        StandardUseTriggers.Fire(ctx, UseTiming.Contact, _heldItemTrigger, _heldItemTiming, _targetTrigger, _targetTiming);
        yield return motion.WaitDone();
    }
}