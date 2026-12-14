using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

static class MovementActions
{
    // animator names
    static readonly int HorizontalHash = Animator.StringToHash("Horizontal");
    static readonly int VerticalHash = Animator.StringToHash("Vertical");
    static readonly int MotionSpeedHash = Animator.StringToHash("MotionSpeed");
    static readonly int TurnAngleHash = Animator.StringToHash("TurnAngle");
    static readonly int DoTurnHash = Animator.StringToHash("DoTurn");
    static readonly int TurnInPlaceHash = Animator.StringToHash("TurnInPlace");
    
    // movement queue
    static readonly Dictionary<NPC, Coroutine> activeTurns = new();
    // move spot handling
    const string MoveSpotTag = "MoveSpot";
    // A walk fails as stuck when the NPC gets no closer than this in StuckSeconds, for example when someone stands on its spot
    const float StuckSeconds = 3f;
    const float StuckProgress = 0.1f;
    static readonly List<Transform> moveSpotBuffer = new();
    // path calculation
    static NavMeshPath pathBuffer;                       // created lazily, NavMeshPath can't be built in a static initializer safely
    static readonly Vector3[] cornerBuffer = new Vector3[128];
    static readonly List<(Transform spot, float length)> rankedSpots = new();

    public static AnimAction Build(NPC agent, TransOrPos pos, ActionData action, AgentSystem context = null)
    {
        // --- Look setup -------------------------------------------------------
        // Same target point Grab uses (GrabSpot if the object has one), cached so FindDeep isn't run every frame.
        Transform lookTransform = pos.IsTransform ? pos.transform : null;
        Transform lookSpot = null;
        Vector3 lastLookPos = pos.position;

        Vector3 GetLookPos()
        {
            // If the target was destroyed, keep returning its last known position
            if (lookTransform != null)
                lastLookPos = lookSpot != null ? lookSpot.position : pos.position;
            return lastLookPos;
        }

        LookHandle look = null;
        // ----------------------------------------------------------------------

        Coroutine walkRoutine = null;
        string error = null;
        bool requestedMove = false;
        // Set once the NPC stands at its destination, so it keeps that spot reserved while it stays there
        bool arrived = false;

        string targetLabel = pos.IsTransform && pos.transform != null
            ? pos.transform.name
            : (action?.parameters != null && action.parameters.Length > 0
                ? string.Join(", ", action.parameters)
                : pos.position.ToString());

        void ReportError(string message)
        {
            if (context != null)
                context.ReportActionError(message, agent, action);
            else
                Debug.LogWarning($"[{agent.name}] {message}");
        }

        void start()
        {
            PathYieldHandler.CancelYield(agent);

            if (pos.IsTransform && pos.transform == null)
            {
                error = $"Move target '{targetLabel}' no longer exists.";
                return;
            }

            if (lookTransform != null)
            {
                if(lookTransform.TryGetComponent(out NPC other) && other.LookSpot != null)
                    lookSpot = other.LookSpot;
                else
                    lookSpot = lookTransform.FindDeep("GrabSpot");
            }

            if (agent.Nav == null || !agent.Nav.enabled || !agent.Nav.isOnNavMesh)
            {
                error = $"Cannot move to '{targetLabel}': agent is not on a NavMesh.";
                return;
            }

            Vector3 destination = ResolveDestination(agent, pos);

            if (Vector3.Distance(agent.transform.position, destination) > agent.Nav.stoppingDistance + agent.StoppingDistOffset)
            {
                if (!agent.Nav.SetDestination(destination))
                {
                    error = $"Cannot move to '{targetLabel}': failed to set navigation destination.";
                    return;
                }
                requestedMove = true;
            }
        }

        IEnumerator behavior()
        {
            yield return null;
            if (error != null)
            {
                ReportError(error);
                yield break;
            }

            if (pos.IsTransform && pos.transform == null)
            {
                ReportError($"Move target '{targetLabel}' no longer exists.");
                yield break;
            }

            while (agent.Nav.pathPending)
                yield return null;

            if (requestedMove)
            {
                if (!agent.Nav.enabled || !agent.Nav.isOnNavMesh)
                {
                    ReportError($"Cannot move to '{targetLabel}': agent is no longer on a NavMesh.");
                    yield break;
                }

                if (!agent.Nav.hasPath || agent.Nav.pathStatus == NavMeshPathStatus.PathInvalid)
                {
                    ReportError($"Cannot move to '{targetLabel}': no valid path found.");
                    yield break;
                }

                if (agent.Nav.pathStatus == NavMeshPathStatus.PathPartial)
                {
                    ReportError($"Cannot reach '{targetLabel}': path is blocked or unreachable.");
                    yield break;
                }
            }

            Vector3 lookPos = GetLookPos();

            if (!agent.Nav.hasPath || agent.Nav.remainingDistance <= agent.Nav.stoppingDistance + agent.StoppingDistOffset)
            {
                yield return StartTurnOrLook(agent, GetLookPos, agent.LookProfile.WalkLinger);
            }
            else
            {
                PathYieldHandler.ClearPathFor(agent, forceCheck: true);
                yield return WaitForTurn(agent);

                if (lookTransform != null) look = agent.Look.Request(GetLookPos, requireSight: true);
                walkRoutine = agent.StartCoroutine(WalkAndFace(agent, lookPos));

                yield return WaitForArrivalOrStuck(agent.Nav, () => PathYieldHandler.ClearPathFor(agent));
                if (walkRoutine != null)
                {
                    agent.StopCoroutine(walkRoutine);
                    walkRoutine = null;
                }

                if (pos.IsTransform && pos.transform == null)
                {
                    ReportError($"Move target '{targetLabel}' was destroyed while moving.");
                    yield break;
                }

                if (!agent.Nav.enabled || !agent.Nav.isOnNavMesh)
                {
                    ReportError($"Movement to '{targetLabel}' interrupted: agent left NavMesh.");
                    yield break;
                }

                if (agent.Nav.hasPath && agent.Nav.pathStatus != NavMeshPathStatus.PathComplete)
                {
                    ReportError($"Could not reach '{targetLabel}': path became blocked or invalid.");
                    yield break;
                }

                if (agent.Nav.hasPath && agent.Nav.remainingDistance > agent.Nav.stoppingDistance + agent.StoppingDistOffset + 0.5f)
                {
                    ReportError($"Could not reach '{targetLabel}': agent got stuck before arriving.");
                    yield break;
                }
                agent.StartCoroutine( BlendToIdle(agent));

                yield return StartTurnOrLook(agent, GetLookPos, 2);
            }

            arrived = true;
        }

        void end()
        {
            if (!arrived) MovementReservation.Release(agent);

            agent.Look.Release(look, agent.LookProfile.WalkLinger);
            look = null;

            if (walkRoutine != null)
            {
                agent.StopCoroutine(walkRoutine);
                walkRoutine = null;
            }
            agent.GrabReceiver.EndTurnCorrection();

            agent.Nav.ResetPath();
            agent.Nav.isStopped = false;
        }

        return new AnimAction(action, start, behavior(), end);
    }
    // Like Utils.MonitorMovement, but gives up when the NPC stops getting closer. The checks after it then report the
    // NPC as stuck, instead of it walking on the spot forever. Time spent turning in place (isStopped) does not count
    static IEnumerator WaitForArrivalOrStuck(NavMeshAgent nav, System.Action onTick = null)
    {
        yield return new WaitUntil(() => !nav.pathPending);

        float closest = float.MaxValue;
        float noProgressFor = 0f;
        while (Utils.IsAgentMoving(nav) || nav.isStopped)
        {
            if (!nav.isStopped)
            {
                onTick?.Invoke();
                if (nav.remainingDistance < closest - StuckProgress)
                {
                    closest = nav.remainingDistance;
                    noProgressFor = 0f;
                }
                else
                {
                    noProgressFor += Time.deltaTime;
                    if (noProgressFor > StuckSeconds) yield break;
                }
            }
            yield return null;
        }
    }

    internal static IEnumerator WalkDirectRoutine(NPC agent, Vector3 destination, System.Action<Coroutine> onWalkStarted)
    {
        yield return WaitForTurn(agent);

        if (agent == null || agent.Nav == null || !agent.Nav.enabled || !agent.Nav.isOnNavMesh)
            yield break;

        if (!agent.Nav.SetDestination(destination))
            yield break;

        while (agent.Nav.pathPending)
            yield return null;

        if (!agent.Nav.hasPath || agent.Nav.pathStatus == NavMeshPathStatus.PathInvalid)
            yield break;

        if (agent.Nav.remainingDistance > agent.Nav.stoppingDistance + agent.StoppingDistOffset)
        {
            Coroutine walk = agent.StartCoroutine(WalkAndFace(agent, destination));
            onWalkStarted?.Invoke(walk);

            yield return WaitForArrivalOrStuck(agent.Nav);

            if (walk != null)
            {
                agent.StopCoroutine(walk);
                onWalkStarted?.Invoke(null);
            }

            if (agent != null)
                yield return BlendToIdle(agent);
        }
    }

    /// Move spot of the item if it has a free one, otherwise the old standoff/ring behaviour.
    static Vector3 ResolveDestination(NPC agent, TransOrPos pos)
    {
        if (pos.IsTransform && pos.transform != null &&
            TryReserveClosestMoveSpot(agent, pos.transform, out Vector3 moveSpot))
            return moveSpot;

        return ResolveStandoffDestination(agent, pos);
    }

    /// Finds all MoveSpot-tagged children of the item, ranks them by NavMesh path length
    /// from the agent, and reserves the closest free, reachable one.
    static bool TryReserveClosestMoveSpot(NPC agent, Transform item, out Vector3 destination)
    {
        destination = default;

        item.GetComponentsInChildren(false, moveSpotBuffer);
        moveSpotBuffer.RemoveAll(t => !t.CompareTag(MoveSpotTag));
        if (moveSpotBuffer.Count == 0) {
            Debug.Log("No move spots for" + item + ", falling back to normal approach");
            return false;
        }

        pathBuffer ??= new NavMeshPath();
        rankedSpots.Clear();

        foreach (Transform spot in moveSpotBuffer)
        {
            Vector3 target = spot.position;
            if (NavMesh.SamplePosition(target, out var hit, 3f, NavMesh.AllAreas))
                target = hit.position;

            // Agent.CalculatePath respects the agent's area mask and agent type
            if (!agent.Nav.CalculatePath(target, pathBuffer)) continue;
            if (pathBuffer.status != NavMeshPathStatus.PathComplete) continue;   // unreachable or partial

            rankedSpots.Add((spot, PathLength(pathBuffer)));
        }

        if (rankedSpots.Count == 0)
        {
            Debug.LogWarning("No move spots are reachable for " + item);
            return false;
        }

        rankedSpots.Sort((a, b) => a.length.CompareTo(b.length));

        NPC[] others = Object.FindObjectsByType<NPC>();

        foreach (var (spot, _) in rankedSpots)
        {
            if (SomeoneStandsOn(agent, others, spot.position)) continue;
            if (MovementReservation.TryReserveExact(agent, spot.position, out destination))
                return true;
        }

        return false;
    }

    // Compared on the floor plane only, because a spot and an NPC's pivot are not at the same height
    static bool SomeoneStandsOn(NPC self, NPC[] npcs, Vector3 spot)
    {
        const float occupiedRadius = 0.5f;
        foreach (NPC npc in npcs)
        {
            if (npc == self) continue;
            Vector3 d = npc.transform.position - spot;
            d.y = 0f;
            if (d.sqrMagnitude < occupiedRadius * occupiedRadius) return true;
        }
        return false;
    }

    static float PathLength(NavMeshPath path)
    {
        int count = path.GetCornersNonAlloc(cornerBuffer);
        float length = 0f;
        for (int i = 1; i < count; i++)
            length += Vector3.Distance(cornerBuffer[i - 1], cornerBuffer[i]);
        return length;
    }

    /// Original behaviour: reserve a ring spot around the target (with standoff) or approach it.
    static Vector3 ResolveStandoffDestination(NPC agent, TransOrPos pos)
    {
        float standoff = agent.Nav.radius + agent.StandoffOffset;
        if (pos.IsTransform && pos.transform != null && pos.transform.TryGetComponent(out NavMeshAgent other))
            standoff += other.radius;

        float startRadius = pos.IsTransform ? standoff : 0f;

        if (MovementReservation.TryReserve(agent, pos.position, out Vector3 spot, agent.ReserveSpacing, startRadius))
            return spot;

        if (pos.IsTransform)
            return MovementReservation.ApproachPoint(agent, pos.transform, agent.ApproachGap);

        return pos.position;
    }

    public static Coroutine StartTurn(NPC agent, Vector3 targetPosition)
    {
        activeTurns.TryGetValue(agent, out var previous);
        var routine = agent.StartCoroutine(SerialTurn(agent, previous, targetPosition));
        activeTurns[agent] = routine;
        return routine;
    }

    static IEnumerator SerialTurn(NPC agent, Coroutine previous, Vector3 targetPosition)
    {
        if (previous != null) yield return previous;
        yield return TurnTowards(agent, targetPosition);
    }

    // Like StartTurn, but when the target is already within agent.LookOnlyAngle the NPC only looks at it.
    // It sits in the same queue, so the angle is checked after earlier turns have finished.
    public static Coroutine StartTurnOrLook(NPC agent, System.Func<Vector3> getTarget, float lookSeconds)
    {
        activeTurns.TryGetValue(agent, out var previous);
        var routine = agent.StartCoroutine(SerialTurnOrLook(agent, previous, getTarget, lookSeconds));
        activeTurns[agent] = routine;
        return routine;
    }

    public static IEnumerator FaceOrLook(NPC agent, System.Func<Vector3> getTarget, float lookSeconds)
    {
        yield return StartTurnOrLook(agent, getTarget, lookSeconds);
    }

    static IEnumerator SerialTurnOrLook(NPC agent, Coroutine previous, System.Func<Vector3> getTarget, float lookSeconds)
    {
        if (previous != null) yield return previous;

        Vector3 target = getTarget();
        if (IsWithinLookAngle(agent, target))
        {
            // Not awaited, so the look doesn't block the turn queue
            agent.StartCoroutine(HoldLook(agent, getTarget, lookSeconds));
            yield break;
        }

        yield return TurnTowards(agent, target);
    }

    static bool IsWithinLookAngle(NPC agent, Vector3 target)
    {
        Vector3 flatDir = target - agent.transform.position;
        flatDir.y = 0f;
        if (flatDir.sqrMagnitude < 0.0001f) return true;

        float angle = Vector3.Angle(agent.transform.forward, flatDir);
        return angle <= agent.LookProfile.LookOnlyAngle;
    }

    static IEnumerator HoldLook(NPC agent, System.Func<Vector3> getTarget, float seconds)
    {
        LookHandle handle = agent.Look.Request(getTarget, requireSight: false);
        yield return new WaitForSeconds(seconds);
        agent.Look.Release(handle);
    }

    public static IEnumerator WaitForTurn(NPC agent)
    {
        if (activeTurns.TryGetValue(agent, out var c) && c != null)
            yield return c;
    }

    public static IEnumerator EnsureFacing(NPC agent, Vector3 targetPosition, float maxTurnAngle = 40f)
    {
        Vector3 flatDir = targetPosition - agent.transform.position;
        flatDir.y = 0f;

        if (flatDir.sqrMagnitude > 0.0001f)
        {
            yield return WaitForTurn(agent);

            yield return null;
            while (agent.Anim.IsInTransition(0))
                yield return null;

            float turnAngle = Vector3.SignedAngle(agent.transform.forward, flatDir, Vector3.up);
            if (Mathf.Abs(turnAngle) > maxTurnAngle)
                yield return StartTurn(agent, targetPosition);
        }
    }

    
    public static IEnumerator TurnTowards(NPC agent, Vector3 targetPosition)
    {
        Vector3 dir = targetPosition - agent.transform.position;
        return TurnTowardsDirection(agent, dir);
    }

    public static IEnumerator TurnTowardsDirection(NPC agent, Vector3 direction, bool releaseOnTransition = false)
    {
        direction.y = 0f;
        if (direction.sqrMagnitude < 0.0001f) yield break;

        direction.Normalize();
        float turnAngle = Vector3.SignedAngle(agent.transform.forward, direction, Vector3.up);
        Quaternion targetRot = Quaternion.LookRotation(direction, Vector3.up);

        if (Mathf.Abs(turnAngle) < agent.AngleForLerpRotation)
        {
            while (Quaternion.Angle(agent.transform.rotation, targetRot) > 0.1f)
            {
                agent.transform.rotation = Quaternion.Lerp(agent.transform.rotation, targetRot, 15f * Time.deltaTime);
                yield return null;
            }
            agent.transform.rotation = targetRot;
            yield break;
        }
        NavMeshAgent nav = agent.Nav;
        nav.isStopped = true;
        agent.Anim.SetFloat(TurnAngleHash, turnAngle);
        agent.Anim.SetTrigger(DoTurnHash);

        float targetYaw = Quaternion.LookRotation(direction, Vector3.up).eulerAngles.y;
        var receiver = agent.GrabReceiver;
        receiver.BeginTurnCorrection(targetYaw);

        yield return Utils.MonitorAnimatorState(agent.Anim, TurnInPlaceHash, exitOnTransition: releaseOnTransition);

        receiver.EndTurnCorrection();
        nav.isStopped = false;
    }

    static IEnumerator BlendToIdle(NPC agent)
    {
        var anim = agent.Anim;
        float dampTime = agent.DampTime;

        while (Mathf.Abs(anim.GetFloat(HorizontalHash)) > 0.01f ||
               Mathf.Abs(anim.GetFloat(VerticalHash)) > 0.01f ||
               Mathf.Abs(anim.GetFloat(MotionSpeedHash) - 1f) > 0.01f)
        {
            anim.SetFloat(HorizontalHash, 0f, dampTime, Time.deltaTime);
            anim.SetFloat(VerticalHash, 0f, dampTime, Time.deltaTime);
            anim.SetFloat(MotionSpeedHash, 1f, dampTime, Time.deltaTime);
            yield return null;
        }

        anim.SetFloat(HorizontalHash, 0f);
        anim.SetFloat(VerticalHash, 0f);
        anim.SetFloat(MotionSpeedHash, 1f);
    }

    static IEnumerator WalkAndFace(NPC agent, Vector3 pos)
    {
        var nav = agent.Nav;

        Vector3 initialDir = nav.steeringTarget - agent.transform.position;
        initialDir.y = 0f;


        while (nav.remainingDistance > nav.stoppingDistance + agent.StoppingDistOffset)
        {
            Vector3 targetDir = nav.remainingDistance < agent.FaceDistance
                ? pos - agent.transform.position
                : nav.desiredVelocity;
            targetDir.y = 0f;

            float h = 0f;
            float v = 0f;

            if (targetDir.sqrMagnitude > 0.001f)
            {
                Vector3 normTarget = targetDir.normalized;
                float angle = Vector3.SignedAngle(agent.transform.forward, normTarget, Vector3.up);
                h = Mathf.Clamp(angle / agent.MaxTurnAngle, -1f, 1f);
                v = Mathf.Max(0f, Vector3.Dot(agent.transform.forward, normTarget));
            }

            float currentSpeed = nav.velocity.magnitude;
            float motionSpeed = (agent.WalkSpeedMult > 0.001f) ? (currentSpeed / agent.WalkSpeedMult) : 1f;
            if (currentSpeed > 0.05f)
                motionSpeed = Mathf.Max(motionSpeed, 0.5f);

            agent.Anim.SetFloat(HorizontalHash, h, agent.DampTime, Time.deltaTime);
            agent.Anim.SetFloat(VerticalHash, v, agent.DampTime, Time.deltaTime);
            agent.Anim.SetFloat(MotionSpeedHash, motionSpeed, agent.DampTime, Time.deltaTime);

            yield return null;
        }
    }
}