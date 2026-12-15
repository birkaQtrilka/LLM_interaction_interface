using UnityEngine;

/// <summary>
/// Remembers what the NPC should face when it has nothing to do:
/// the last item it used or the last agent it talked to for a while,
/// then a default point once it has been idle for FocusSeconds.
/// </summary>
public class InterestPointController : MonoBehaviour
{
    [SerializeField] NPC npc;

    [Tooltip("Where the NPC faces once the focus timer has run out (e.g. a spot in the middle of the room)")]
    [SerializeField] Transform defaultPoint;

    [Tooltip("How long the NPC keeps facing its last item / conversation partner while idle")]
    [SerializeField, Min(0f)] float focusSeconds = 10f;

    // Focus target: either a tracked transform (with an optional look spot) or a fixed position
    Transform focusTarget;
    Transform focusSpot;
    Vector3 focusFixedPos;
    bool hasFixedPos;

    int busyCount;          // number of actions currently running
    float idleSince;        // when the last action ended (or the last interest was set)
    bool defaultApplied;    // the turn to the default point has already been done for this idle period
    [SerializeField] bool debugLog = true;

    void Log(string msg)
    {
        if (debugLog) Debug.Log($"[Interest:{name}] {msg}", this);
    }

    [ContextMenu("Dump State")]
    void DumpState()
    {
        Debug.Log($"[Interest:{name}] npc={(npc != null)} nav={(npc != null && npc.Nav != null)} " +
                  $"busyCount={busyCount} idleTime={IdleTime:F1} focusActive={FocusActive} defaultApplied={defaultApplied} " +
                  $"defaultPoint={(defaultPoint != null)} focusTarget={(focusTarget != null)} fixedPos={hasFixedPos} " +
                  $"yielding={(npc != null && PathYieldHandler.IsYielding(npc))} " +
                  $"moving={(npc != null && npc.Nav != null && Utils.IsAgentMoving(npc.Nav))}", this);
    }
    void Awake()
    {
        if (npc == null) npc = GetComponent<NPC>();
    }

    void Start()
    {
        idleSince = Time.time;
    }

    // ---------- Action tracking (timer reset) ----------

    /// <summary>Call when any action starts. While actions run, the focus timer is held at zero.</summary>
    public void NotifyActionStarted()
    {
        busyCount++;
        defaultApplied = false;
    }

    /// <summary>Call when any action ends (including when it is cancelled). The focus timer starts counting from here.</summary>
    public void NotifyActionEnded()
    {
        busyCount = Mathf.Max(0, busyCount - 1);
        idleSince = Time.time;
        defaultApplied = false;
    }

    float IdleTime => busyCount > 0 ? 0f : Time.time - idleSince;
    bool FocusActive => IdleTime < focusSeconds;

    // ---------- Setting the interest ----------

    /// <summary>The NPC just used / interacted with this item. Uses its GrabSpot if it has one.</summary>
    public void SetItemInterest(Transform item)
    {
        if (item == null) return;
        SetInterest(item, item.FindDeep("GrabSpot"));
    }

    /// <summary>The NPC just talked to this agent. Uses the agent's LookSpot (eyes) if it has one.</summary>
    public void SetInterest(NPC other)
    {
        if (other == null) return;
        SetInterest(other.transform, other.LookSpot);
    }

    public void SetInterest(Transform target, Transform spot = null)
    {
        if (target == null) return;
        focusTarget = target;
        focusSpot = spot;
        hasFixedPos = false;
        RestartTimer();
    }

    public void SetInterest(Vector3 position)
    {
        focusTarget = null;
        focusSpot = null;
        focusFixedPos = position;
        hasFixedPos = true;
        RestartTimer();
    }

    void RestartTimer()
    {
        idleSince = Time.time;
        defaultApplied = false;
    }

    // ---------- Facing ----------

    /// <summary>
    /// Turns the NPC toward its current interest point: the focus target while the timer is running,
    /// otherwise the default point. Goes through the normal turn queue, so a walk that starts afterwards waits for it.
    /// </summary>
    public void FaceInterest()
    {
        if (npc == null || !TryGetFacePosition(out Vector3 pos)) return;

        // Facing the default point (timer expired) is the one-time turn for this idle period,
        // so Update must not turn again. The flag is cleared by the next action or new interest.
        if (!FocusActive) defaultApplied = true;
        Log($"FaceInterest -> {pos} (focusActive={FocusActive})");
        MovementActions.StartTurn(npc, pos);
    }

    bool TryGetFacePosition(out Vector3 pos)
    {
        if (FocusActive && TryGetFocusPosition(out pos))
            return true;

        if (defaultPoint != null)
        {
            pos = defaultPoint.position;
            return true;
        }

        // No default point set: keep facing the last interest
        return TryGetFocusPosition(out pos);
    }

    bool TryGetFocusPosition(out Vector3 pos)
    {
        pos = default;

        if (hasFixedPos)
            pos = focusFixedPos;
        else if (focusTarget != null)
            pos = focusSpot != null ? focusSpot.position : focusTarget.position;
        else
            return false;   // nothing set, or the target was destroyed

        // Ignore targets that sit on the NPC itself (e.g. an item now held in its hand)
        Vector3 flat = pos - transform.position;
        flat.y = 0f;
        return flat.sqrMagnitude > 0.09f;
    }

    void Update()
    {
        // When the focus timer runs out while idle, turn to the default point once
        if (defaultApplied || busyCount > 0 || npc == null || npc.Nav == null) return;
        if (IdleTime < focusSeconds) return;
        if (PathYieldHandler.IsYielding(npc) || Utils.IsAgentMoving(npc.Nav)) return;

        FaceInterest();   // sets defaultApplied itself, since the timer has expired
    }
}