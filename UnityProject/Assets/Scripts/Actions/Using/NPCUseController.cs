using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>Handle returned to the Use action. Done is set when the use finished, failed or was cancelled.</summary>
public sealed class UseSession
{
    public bool Done { get; internal set; }
    public string Error { get; internal set; }
}

/// <summary>Per-NPC host for use scripts: playback, lock, safety timeouts and cleanup. Put on the NPC root.</summary>
[DisallowMultipleComponent]
public class NPCUseController : MonoBehaviour
{
    [Header("ItemUse layer slots")]
    [Tooltip("The placeholder clip (UseSlot.anim) that the 'Use' state in MetaHuman.controller references. It is overridden per use.")]
    [SerializeField] private AnimationClip _useSlotClip;
    [SerializeField] private string _useState = "Use";
    [SerializeField] private string _emptyState = "Empty";
    [Tooltip("Float parameter driving the Use state's Speed Multiplier. Optional.")]
    [SerializeField] private string _speedParameter = "UseSpeed";
    [Tooltip("Seconds to blend the arms into and out of the use clip, so they do not snap")]
    [SerializeField, Min(0f)] private float _blendTime = 0.25f;

    [Header("Safety")]
    [SerializeField, Min(0.1f)] private float _stateEnterTimeout = 1f;
    [Tooltip("Hard limit for a whole use (the script included).")]
    [SerializeField, Min(1f)] private float _maxDuration = 30f;

    [Header("A/B Control")]
    [Tooltip("When true, the first NPC motion of every use (clip or reach) plays Default Use Clip instead, and later NPC motions are skipped. Object triggers still fire.")]
    [SerializeField] private bool _controlMode = false;
    [SerializeField] private AnimationClip _defaultUseClip;
    [Tooltip("Normalized time (0-1) at which the default clip 'makes contact' in control mode.")]
    [SerializeField, Range(0f, 1f)] private float _defaultContactTime = 0.5f;

    private NPC _npc;
    private UseSession _active;
    private UseContext _ctx;
    private bool _slotOverridden;
    private bool _controlMotionPlayed;
    private MotionHandle _clipHandle;
    private GrabIK _ownedReachIK;
    private readonly List<KeyValuePair<AnimationClip, AnimationClip>> _pairs = new();
    private readonly List<GameObject> _tempProxies = new();

    public bool IsUsing => _active != null;
    public bool ControlMode { get => _controlMode; set => _controlMode = value; }
    internal NPC Npc => _npc;

    private void Awake()
    {
        _npc = GetComponent<NPC>();
        if (_npc == null) _npc = GetComponentInParent<NPC>();
    }

    private void OnDisable()
    {
        if (_active != null) Finish(_active, "Use cancelled: NPC disabled.");
    }

    public UseSession Begin(ResolvedUseInteraction use, out string error)
    {
        error = null;
        if (_npc == null || _npc.Anim == null) { error = $"{name}: NPC or Animator missing."; return null; }
        if (_active != null) { error = $"{_npc.name} is already using something."; return null; }

        var hand = _npc.Hand;
        if (hand != null && (hand.State == HandState.Grabbing || hand.State == HandState.Releasing))
        { error = $"{_npc.name}'s hand is busy ({hand.State}); cannot use now."; return null; }

        var session = new UseSession();
        _active = session;
        _ctx = new UseContext(this, use);
        _controlMotionPlayed = false;
        _clipHandle = null;
        StartCoroutine(Run(_ctx, session));
        return session;
    }

    /// <summary>Called from AnimAction.end. Safe if the session already finished or is null.</summary>
    public void Cancel(UseSession session)
    {
        if (session == null || session != _active) return;
        _ctx?.Fail("Use cancelled.");
        Finish(session, "Use cancelled.");
    }


    private IEnumerator Run(UseContext ctx, UseSession session)
    {
        IEnumerator script = null;
        string startError = null;
        try { script = ctx.Profile.Perform(ctx); }
        catch (Exception e)
        {
            Debug.LogException(e, this);
            startError = $"Use script '{ctx.Profile.name}' threw {e.GetType().Name}: {e.Message}";
        }
        if (script == null)
        {
            Finish(session, startError ?? $"Use profile '{ctx.Profile.name}' returned no behavior.");
            yield break;
        }

        bool scriptDone = false;
        StartCoroutine(RunScript(script, ctx, () => scriptDone = true));

        float elapsed = 0f;
        while (!scriptDone && ctx.Error == null)
        {
            string problem = Watchdog(ctx);
            if (problem != null) { ctx.Fail(problem); break; }

            elapsed += Time.deltaTime;
            if (elapsed >= _maxDuration) { ctx.Fail("Use timed out."); break; }
            yield return null;
        }

        Finish(session, ctx.Error);
    }

    /// <summary>Steps the script (and its nested coroutines) by hand so exceptions become use errors.</summary>
    private IEnumerator RunScript(IEnumerator script, UseContext ctx, Action onDone)
    {
        var stack = new Stack<IEnumerator>();
        stack.Push(script);

        while (stack.Count > 0 && ctx.Error == null)
        {
            var top = stack.Peek();
            bool moved = false;
            object current = null;
            try
            {
                moved = top.MoveNext();
                if (moved) current = top.Current;
            }
            catch (Exception e)
            {
                Debug.LogException(e, this);
                ctx.Fail($"Use script '{ctx.Profile.name}' threw {e.GetType().Name}: {e.Message}");
                break;
            }

            if (!moved) { stack.Pop(); continue; }
            if (current is IEnumerator inner) { stack.Push(inner); continue; }
            yield return current;
        }

        onDone();
    }

    private string Watchdog(UseContext ctx)
    {
        var use = ctx.Resolved;
        if (use.Target == null) return "Use target was destroyed during playback.";
        if (use.HeldInteraction != null && _npc.GetItem() != use.HeldObject) return "Held item was lost during the use.";
        return null;
    }


    internal MotionHandle BeginClip(UseContext ctx, AnimationClip clip, float speed, float contactTime)
    {
        if (ctx != _ctx || ctx.Error != null) return MotionHandle.Completed();
        if (_controlMode) return BeginControlMotion(ctx);
        return StartClip(ctx, clip, speed, contactTime);
    }

    internal MotionHandle BeginReach(UseContext ctx, GrabProfile profile, GrabIKTimings timings, ReachTargetMode mode, bool aimHeldObject = false)
    {
        if (ctx != _ctx || ctx.Error != null) return MotionHandle.Completed();
        if (_controlMode) return BeginControlMotion(ctx);

        if (profile == null || timings == null) return FailMotion(ctx, "Reach needs a GrabProfile and GrabIKTimings.");

        var hand = _npc.Hand;
        var ik = hand != null ? hand.IK : null;
        if (ik == null) return FailMotion(ctx, $"{_npc.name} has no GrabIK.");
        if (ik.IsReaching) return FailMotion(ctx, $"{_npc.name} is already reaching; cannot use now.");

        Transform point = ResolveReachAnchor(ctx.Resolved, mode, out Transform proxy);
        if (point == null) return FailMotion(ctx, "Reach target has no valid interaction point.");
        if (proxy != null) _tempProxies.Add(proxy.gameObject);

        Transform aimObject = aimHeldObject && ctx.Resolved.UsesHeldItem ? ctx.Resolved.HeldObject : null;
        _ownedReachIK = ik;
        var handle = new MotionHandle { Started = true };
        StartCoroutine(ReachRoutine(ctx, ik, point, proxy, profile, timings, handle, aimObject));
        return handle;
    }

    private static MotionHandle FailMotion(UseContext ctx, string error)
    {
        ctx.Fail(error);
        return MotionHandle.Completed();
    }

    /// <summary>Control mode: only the first NPC motion plays (the default clip). Later ones are skipped.</summary>
    private MotionHandle BeginControlMotion(UseContext ctx)
    {
        if (_controlMotionPlayed) return MotionHandle.Completed();
        _controlMotionPlayed = true;
        if (_defaultUseClip == null) return FailMotion(ctx, $"{name}: Default Use Clip is not assigned (control mode).");
        return StartClip(ctx, _defaultUseClip, 1f, _defaultContactTime);
    }

    private MotionHandle StartClip(UseContext ctx, AnimationClip clip, float speed, float contactTime)
    {
        if (clip == null) return FailMotion(ctx, "Use clip is not assigned.");
        if (_useSlotClip == null) return FailMotion(ctx, $"{name}: Use Slot Clip is not assigned.");
        if (_clipHandle != null && !_clipHandle.Finished) return FailMotion(ctx, "NPC is already playing a use clip.");

        var handle = new MotionHandle();
        _clipHandle = handle;
        StartCoroutine(ClipRoutine(ctx, handle, clip, Mathf.Max(0.01f, speed), Mathf.Clamp01(contactTime)));
        return handle;
    }

    private IEnumerator ClipRoutine(UseContext ctx, MotionHandle handle, AnimationClip clip, float speed, float contactTime)
    {
        var anim = _npc != null ? _npc.Anim : null;
        if (anim == null) { ctx.Fail("NPC or Animator missing."); yield break; }

        var overrides = NPCAnimatorOverrides.GetOrCreate(anim);
        if (overrides == null) { ctx.Fail("Animator has no controller."); yield break; }

        _pairs.Clear();
        _pairs.Add(new KeyValuePair<AnimationClip, AnimationClip>(_useSlotClip, clip));
        overrides.ApplyOverrides(_pairs);
        _slotOverridden = true;
        if (HasFloat(anim, _speedParameter)) anim.SetFloat(_speedParameter, speed);

        int layer = (int)NPC_AnimLayer.ItemUse;
        int hash = Animator.StringToHash(_useState);
        anim.CrossFadeInFixedTime(hash, _blendTime, layer, 0f);
        yield return null; // the blend only starts on the next animator update

        // Wait until the blend into the new Use is done. After an earlier clip, the old Use state may still be current.
        float waited = 0f;
        while (anim.IsInTransition(layer) || anim.GetCurrentAnimatorStateInfo(layer).shortNameHash != hash)
        {
            waited += Time.deltaTime;
            if (waited > _stateEnterTimeout)
            {
                ctx.Fail($"ItemUse layer never entered state '{_useState}'.");
                yield break;
            }
            yield return null;
        }

        handle.Started = true;

        float elapsed = 0f;
        while (true)
        {
            var info = anim.GetCurrentAnimatorStateInfo(layer);
            if (info.shortNameHash != hash) { ctx.Fail("Use animation was interrupted."); yield break; }

            float t = info.normalizedTime;
            handle.Progress = Mathf.Clamp01(t);
            if (!handle.Contacted && t >= contactTime) handle.Contacted = true;
            if (t >= 1f) break;

            elapsed += Time.deltaTime;
            if (elapsed >= _maxDuration) { ctx.Fail("Use clip timed out."); yield break; }
            yield return null;
        }

        handle.Contacted = true; // guarantee contact even if the clip jumped past ContactTime
        handle.Progress = 1f;
        handle.Finished = true;
    }

    private IEnumerator ReachRoutine(UseContext ctx, GrabIK ik, Transform point, Transform proxy,
        GrabProfile profile, GrabIKTimings timings, MotionHandle handle, Transform aimObject)
    {
        Pos last = new Pos(point);
        Pos Evaluate()
        {
            if (point != null) last = new Pos(point);
            return last;
        }
        void OnContact()
        {
            handle.Contacted = true;
            handle.Progress = 1f;
        }

        yield return ik.ReachRoutine(Evaluate, profile, OnContact, timings, aimObject);

        if (proxy != null)
        {
            _tempProxies.Remove(proxy.gameObject);
            Destroy(proxy.gameObject);
        }
        if (_ownedReachIK == ik) _ownedReachIK = null;

        handle.Finished = true;
        if (!handle.Contacted) ctx.Fail("Reach ended without contact (missing dependencies or interrupted).");
    }

    // ????????????????????????? cleanup ?????????????????????????

    private void Finish(UseSession session, string error)
    {
        if (session != _active) return;
        _active = null;

        var ctx = _ctx;
        _ctx = null;
        if (ctx != null) ctx.End();

        if (_ownedReachIK != null) { _ownedReachIK.CancelReach(); _ownedReachIK = null; } // no-op if already finished
        StopAllCoroutines(); // prevents late callbacks from the script or motion routines

        foreach (var go in _tempProxies)
            if (go != null) Destroy(go);
        _tempProxies.Clear();
        _clipHandle = null;

        var anim = _npc != null ? _npc.Anim : null;
        if (anim != null)
        {
            int layer = (int)NPC_AnimLayer.ItemUse;
            // Always, because a use cancelled during its blend-in is not the current state yet. Only this controller uses this layer
            anim.CrossFadeInFixedTime(Animator.StringToHash(_emptyState), _blendTime, layer);

            // The use clip stays in the slot while the arms blend out. The next clip replaces it anyway
            if (_slotOverridden && HasFloat(anim, _speedParameter)) anim.SetFloat(_speedParameter, 1f);
        }
        _slotOverridden = false;
        session.Error = error;
        session.Done = true;
    }

    private static bool HasFloat(Animator a, string p)
    {
        if (string.IsNullOrEmpty(p)) return false;
        foreach (var x in a.parameters)
            if (x.name == p && x.type == AnimatorControllerParameterType.Float) return true;
        return false;
    }

    private static Transform ResolveReachAnchor(ResolvedUseInteraction use, ReachTargetMode mode, out Transform tempProxy)
    {
        tempProxy = null;
        Transform fallback = use.TargetInteraction != null ? use.TargetInteraction.InteractionPoint : null;
        if (fallback == null) fallback = use.Target;

        if (mode != ReachTargetMode.ClosestColliderPoint || use.Target == null || fallback == null)
            return fallback;

        Vector3 refPos = use.HeldObject != null ? use.HeldObject.position : fallback.position;
        Collider[] colliders = use.Target.GetComponentsInChildren<Collider>();

        Collider bestCollider = null;
        Vector3 bestWorldPoint = fallback.position;
        float bestSqrDist = float.MaxValue;

        foreach (var col in colliders)
        {
            if (col == null || !col.enabled || col.isTrigger) continue;

            Vector3 closest = (col is MeshCollider mc && !mc.convex)
                ? col.bounds.ClosestPoint(refPos)
                : col.ClosestPoint(refPos);

            float sqr = (closest - refPos).sqrMagnitude;
            if (sqr < bestSqrDist)
            {
                bestSqrDist = sqr;
                bestWorldPoint = closest;
                bestCollider = col;
            }
        }

        if (bestCollider == null) return fallback;

        // Attach a lightweight proxy to the hit collider so it moves with the target
        // without sliding continuously as the held item moves toward it.
        var go = new GameObject("TempReachPoint");
        tempProxy = go.transform;
        tempProxy.SetParent(bestCollider.transform, false);
        tempProxy.position = bestWorldPoint;
        tempProxy.rotation = fallback.rotation;
        return tempProxy;
    }
}