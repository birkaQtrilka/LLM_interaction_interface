using System.Collections;
using UnityEngine;

/// <summary>Progress of one NPC motion (clip or reach) started from a use script.</summary>
public sealed class MotionHandle
{
    /// <summary>Clip: the Use state was entered. Reach: true immediately.</summary>
    public bool Started { get; internal set; }
    /// <summary>Clip: normalized time reached the contact time. Reach: the hand actually made contact.</summary>
    public bool Contacted { get; internal set; }
    public bool Finished { get; internal set; }
    /// <summary>Clip: 0-1 normalized time. Reach: 0 until contact, then 1.</summary>
    public float Progress { get; internal set; }

    internal static MotionHandle Completed() =>
        new MotionHandle { Started = true, Contacted = true, Finished = true, Progress = 1f };

    public IEnumerator WaitStarted() { while (!Started && !Finished) yield return null; }
    public IEnumerator WaitContact() { while (!Contacted && !Finished) yield return null; }
    public IEnumerator WaitNormalized(float t) { while (!Finished && Progress < t) yield return null; }
    public IEnumerator WaitDone() { while (!Finished) yield return null; }
}

/// <summary>The NPC party of a use. Thin facade over NPCUseController, which owns playback and cleanup.</summary>
public sealed class UseActor
{
    private readonly NPCUseController _controller;
    private readonly UseContext _ctx;

    internal UseActor(NPCUseController controller, UseContext ctx) { _controller = controller; _ctx = ctx; }

    public NPC Npc => _controller.Npc;

    /// <summary>Plays a clip on the ItemUse layer. Only one clip can play at a time.</summary>
    public MotionHandle StartClip(AnimationClip clip, float speed = 1f, float contactTime = 0.5f)
        => _controller.BeginClip(_ctx, clip, speed, contactTime);

    /// <summary>Starts a ReachIK reach toward the target. Contact is the real IK contact.</summary>
    public MotionHandle StartReach(GrabProfile profile, GrabIKTimings timings,
        ReachTargetMode targetMode = ReachTargetMode.InteractionPoint, bool aimHeldObject = false)
        => _controller.BeginReach(_ctx, profile, timings, targetMode, aimHeldObject);
}

/// <summary>The held item or the target of a use, as seen by a script. Never null; check Exists / HasAnimator.</summary>
public sealed class UseObject
{
    private readonly UseContext _ctx;

    internal UseObject(UseContext ctx, Transform transform, UseInteractable interactable)
    {
        _ctx = ctx;
        Transform = transform;
        Interactable = interactable;
    }

    public Transform Transform { get; }
    /// <summary>Null for an empty hand, an unrelated held item, or the target in a self-use.</summary>
    public UseInteractable Interactable { get; }
    public Animator Animator => Interactable != null ? Interactable.ResponseAnimator : null;
    public bool Exists => Transform != null;
    public bool HasAnimator => Animator != null;
    public string Name => Transform != null ? Transform.name : "(none)";

    /// <summary>Fires a trigger. Does nothing if there is no animator. Warns if the animator lacks the trigger.</summary>
    public void Trigger(string trigger)
    {
        if (Animator == null || string.IsNullOrWhiteSpace(trigger) || _ctx.IsEnded) return;
        if (!UseInteractable.HasTrigger(Animator, trigger))
        {
            Debug.LogWarning($"Use: '{Name}' has no Animator Trigger '{trigger}'.", Transform);
            return;
        }
        Animator.ResetTrigger(trigger);
        Animator.SetTrigger(trigger);
    }

    public void SetBool(string parameter, bool value)
    {
        if (Animator != null && !_ctx.IsEnded) Animator.SetBool(parameter, value);
    }

    public void SetFloat(string parameter, float value)
    {
        if (Animator != null && !_ctx.IsEnded) Animator.SetFloat(parameter, value);
    }

    /// <summary>Plays a state directly (crossfade if fadeSeconds > 0).</summary>
    public void PlayState(string state, float fadeSeconds = 0f, int layer = 0)
    {
        if (Animator == null || _ctx.IsEnded) return;
        int hash = Animator.StringToHash(state);
        if (!Animator.HasState(layer, hash))
        {
            Debug.LogWarning($"Use: '{Name}' has no state '{state}' on layer {layer}.", Transform);
            return;
        }
        if (fadeSeconds > 0f) Animator.CrossFadeInFixedTime(hash, fadeSeconds, layer);
        else Animator.Play(hash, layer, 0f);
    }

    /// <summary>Waits until the state is entered, then until it reaches normalizedTime (or is left).</summary>
    public IEnumerator WaitForState(string state, int layer = 0, float normalizedTime = 1f, float enterTimeout = 2f)
    {
        if (Animator == null) yield break;
        int hash = Animator.StringToHash(state);
        if (!Animator.HasState(layer, hash))
        {
            Debug.LogWarning($"Use: '{Name}' has no state '{state}' on layer {layer}.", Transform);
            yield break;
        }

        yield return null; // let the animator process the trigger / play call

        float waited = 0f;
        while (Animator != null && Animator.GetCurrentAnimatorStateInfo(layer).shortNameHash != hash)
        {
            waited += Time.deltaTime;
            if (waited > enterTimeout)
            {
                _ctx.Fail($"'{Name}' never entered state '{state}'.");
                yield break;
            }
            yield return null;
        }

        while (Animator != null)
        {
            var info = Animator.GetCurrentAnimatorStateInfo(layer);
            if (info.shortNameHash != hash || info.normalizedTime >= normalizedTime) yield break;
            yield return null;
        }
    }
}

/// <summary>Everything a use script can touch. The script ends the use by returning from Perform.</summary>
public sealed class UseContext
{
    private readonly NPCUseController _controller;
    private bool _ended;

    internal UseContext(NPCUseController controller, ResolvedUseInteraction use)
    {
        _controller = controller;
        Resolved = use;
        Profile = use.Profile;

        Npc = new UseActor(controller, this);
        Held = use.UsesHeldItem
            ? new UseObject(this, use.HeldObject, use.HeldInteraction)
            : new UseObject(this, null, null);
        // In a self-use the target is the held item: no target interactable, so no separate target animation.
        Target = new UseObject(this, use.Target, use.TargetInteraction);
        IsSelfUse = use.UsesHeldItem && use.Target == use.HeldObject;
    }

    public UseActor Npc { get; }
    /// <summary>The held item being used. Exists is false for direct (empty-handed) use.</summary>
    public UseObject Held { get; }
    /// <summary>The object being used. Always has a Transform.</summary>
    public UseObject Target { get; }
    public ResolvedUseInteraction Resolved { get; }
    public UseInteractionProfile Profile { get; }
    public bool IsSelfUse { get; }
    public bool ControlMode => _controller.ControlMode;

    public string Error { get; private set; }
    public bool IsEnded => _ended || Error != null;

    /// <summary>Ends the use with an error. Do 'yield break' right after calling it.</summary>
    public void Fail(string error)
    {
        if (Error == null) Error = string.IsNullOrEmpty(error) ? "Use failed." : error;
    }

    internal void End() => _ended = true;
}