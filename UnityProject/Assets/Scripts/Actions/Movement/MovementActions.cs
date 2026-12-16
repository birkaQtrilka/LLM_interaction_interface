using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.AI;
using static Codice.Client.Common.EventTracking.TrackFeatureUseEvent.Features.DesktopGUI.Filters;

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

    const float BlockedAtDestSeconds = 0.25f;
    const float MaxYieldWaitSeconds = 1.5f;
    const float BlockerCheckInterval = 0.1f;
    // next to the other consts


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

                bool turned = false;
                Vector3 walkDir = Vector3.zero;

                if (agent.Nav.hasPath)
                {
                    walkDir = agent.Nav.steeringTarget - agent.transform.position;
                    walkDir.y = 0f;
                    if (walkDir.sqrMagnitude < 0.0025f)
                    {
                        walkDir = agent.Nav.destination - agent.transform.position;
                        walkDir.y = 0f;
                    }
                    float turnAngle = Vector3.SignedAngle(agent.transform.forward, walkDir, Vector3.up);

                    if (walkDir.sqrMagnitude > 0.0001f && Mathf.Abs(turnAngle) >= agent.AngleToActivateTurnOnWalk)
                    {
                        yield return StartTurn(agent, agent.transform.position + walkDir, releaseOnTransition: true);
                        turned = true;
                    }
                }

                if (lookTransform != null) look = agent.Look.Request(GetLookPos, requireSight: true);

                // Only pre-gas when we actually blended out of a turn, otherwise a standing start stays as it was
                float gas = turned ? agent.PreGasVertical : 0f;
                if (turned && agent.Nav.enabled && agent.Nav.isOnNavMesh)
                    agent.Nav.velocity = walkDir.normalized * agent.Nav.speed * agent.NavKickFactor;

                walkRoutine = agent.StartCoroutine(WalkAndFace(agent, lookPos, gas, agent.PreGasSeconds));

                yield return WaitForArrivalOrStuck(agent, () => PathYieldHandler.ClearPathFor(agent));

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
                if(pos.transform != null) agent.Interest = pos.transform;

                yield return StartTurnOrLook(agent, GetLookPos, agent.LookProfile.WalkLinger);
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


    static IEnumerator WaitForArrivalOrStuck(NPC agent, System.Action onTick = null)
    {
        if (agent == null || agent.Nav == null)
            yield break;

        NavMeshAgent nav = agent.Nav;
        while (agent != null && nav != null && nav.enabled && nav.isOnNavMesh && nav.pathPending)
            yield return null;

        float closest = float.MaxValue;
        float noProgressFor = 0f;
        float blockedAtDestFor = 0f;
        float yieldWaitFor = 0f;
        float nextBlockerCheck = 0f;
        bool pausedForYield = false;
        bool hasBlocker = false;
        bool blockerYielding = false;

        while (agent != null && nav != null && nav.enabled && nav.isOnNavMesh && (Utils.IsAgentMoving(nav) || nav.isStopped))
        {
            // External stop (e.g., TurnTowardsDirection): don't count stuck time or interfere
            if (nav.isStopped && !pausedForYield)
            {
                yield return null;
                continue;
            }

            onTick?.Invoke();

            float arrivalGrace = nav.stoppingDistance + agent.StoppingDistOffset + 0.5f;
            bool nearDest = nav.hasPath && nav.remainingDistance <= arrivalGrace;
            bool movingSlowly = nav.velocity.sqrMagnitude < 0.04f; // < 0.2 m/s

            if (Time.time >= nextBlockerCheck && (pausedForYield || nearDest || movingSlowly))
            {
                nextBlockerCheck = Time.time + BlockerCheckInterval;
                hasBlocker = TryGetBlockingNPCInFront(agent, out blockerYielding);
            }
            else if (!pausedForYield && !nearDest && !movingSlowly)
            {
                hasBlocker = false;
                blockerYielding = false;
            }

            // 1. Pause briefly while a yielding NPC in front moves out of the way
            if (hasBlocker && blockerYielding)
            {
                if (!pausedForYield)
                {
                    pausedForYield = true;
                    nav.isStopped = true;
                }

                yieldWaitFor += Time.deltaTime;
                if (yieldWaitFor > MaxYieldWaitSeconds)
                {
                    nav.isStopped = false;
                    pausedForYield = false;
                    yieldWaitFor = 0f;

                    if (nearDest)
                        yield break;
                }

                yield return null;
                continue;
            }

            if (pausedForYield)
            {
                nav.isStopped = false;
                pausedForYield = false;
                yieldWaitFor = 0f;
            }

            // 2. If a non-yielding NPC blocks the destination and we're barely moving, stop cleanly
            if (nearDest && hasBlocker && movingSlowly)
            {
                blockedAtDestFor += Time.deltaTime;
                if (blockedAtDestFor >= BlockedAtDestSeconds)
                    yield break;
            }
            else
            {
                blockedAtDestFor = 0f;
            }

            // 3. Standard progress check
            if (nav.remainingDistance < closest - StuckProgress)
            {
                closest = nav.remainingDistance;
                noProgressFor = 0f;
            }
            else
            {
                noProgressFor += Time.deltaTime;
                if (noProgressFor > StuckSeconds)
                    yield break;
            }

            yield return null;
        }

        if (pausedForYield && nav != null && nav.enabled && nav.isOnNavMesh)
            nav.isStopped = false;
    }

    static bool TryGetBlockingNPCInFront(NPC agent, out bool blockerIsYielding)
    {
        blockerIsYielding = false;
        NavMeshAgent nav = agent.Nav;
        if (nav == null || !nav.hasPath)
            return false;

        Vector3 myPos = agent.transform.position;
        Vector3 moveDir = nav.steeringTarget - myPos;
        moveDir.y = 0f;
        if (moveDir.sqrMagnitude < 0.0025f)
        {
            moveDir = nav.destination - myPos;
            moveDir.y = 0f;
        }
        if (moveDir.sqrMagnitude < 0.0025f)
            moveDir = agent.transform.forward;

        moveDir.y = 0f;
        if (moveDir.sqrMagnitude < 0.0001f)
            return false;
        moveDir.Normalize();

        bool foundNonYielding = false;
        NPC[] npcs = Object.FindObjectsByType<NPC>();
        foreach (NPC other in npcs)
        {
            if (other == null || other == agent || !other.gameObject.activeInHierarchy || other.Nav == null)
                continue;

            Vector3 toOther = other.transform.position - myPos;
            if (Mathf.Abs(toOther.y) > 1.5f)
                continue;
            toOther.y = 0f;

            float checkDist = nav.radius + other.Nav.radius + 0.3f;
            float distSq = toOther.sqrMagnitude;
            if (distSq > checkDist * checkDist)
                continue;

            bool overlapping = distSq < 0.04f;
            bool inFront = !overlapping && Vector3.Dot(toOther / Mathf.Sqrt(distSq), moveDir) > 0.25f;
            if (!inFront && !overlapping)
                continue;

            if (PathYieldHandler.IsYielding(other))
            {
                blockerIsYielding = true;
                return true;
            }

            foundNonYielding = true;
        }

        return foundNonYielding;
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

            yield return WaitForArrivalOrStuck(agent);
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
        float selfRadius = self.Nav != null ? self.Nav.radius : 0.35f;

        foreach (NPC npc in npcs)
        {
            if (npc == null || npc == self || !npc.gameObject.activeInHierarchy)
                continue;

            float otherRadius = npc.Nav != null ? npc.Nav.radius : 0.35f;
            float occupiedRadius = Mathf.Max(0.5f, selfRadius + otherRadius + 0.15f);

            Vector3 d = npc.transform.position - spot;
            d.y = 0f;
            if (d.sqrMagnitude < occupiedRadius * occupiedRadius)
                return true;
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

    public static Coroutine StartTurn(NPC agent, Vector3 targetPosition, bool releaseOnTransition = false)
    {
        activeTurns.TryGetValue(agent, out var previous);
        var routine = agent.StartCoroutine(SerialTurn(agent, previous, targetPosition, releaseOnTransition));
        activeTurns[agent] = routine;
        return routine;
    }

    static IEnumerator SerialTurn(NPC agent, Coroutine previous, Vector3 targetPosition, bool releaseOnTransition = false)
    {
        if (previous != null) yield return previous;
        yield return TurnTowards(agent, targetPosition, releaseOnTransition);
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

    
    public static IEnumerator TurnTowards(NPC agent, Vector3 targetPosition, bool releaseOnTransition = false)
    {
        Vector3 dir = targetPosition - agent.transform.position;
        return TurnTowardsDirection(agent, dir, releaseOnTransition);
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
        agent.GetComponentInChildren<EmotionalTickPlayer>()?.CancelTick();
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

    static IEnumerator WalkAndFace(NPC agent, Vector3 pos, float preGas = 0f, float preGasSeconds = 0f)
    {
        var nav = agent.Nav;
        const float minWalkAnimSpeed = 0.15f;
        float elapsed = 0f;

        // Written undamped so the very first blend frame already sees walk values
        if (preGas > 0f)
        {
            agent.Anim.SetFloat(VerticalHash, preGas);
            agent.Anim.SetFloat(MotionSpeedHash, 1f);
        }

        while (nav.remainingDistance > nav.stoppingDistance + agent.StoppingDistOffset)
        {
            elapsed += Time.deltaTime;

            // Floor decays to 0 so real velocity takes over smoothly
            float gasFloor = (preGas > 0f && preGasSeconds > 0f)
                ? Mathf.Lerp(preGas, 0f, elapsed / preGasSeconds)
                : 0f;

            float currentSpeed = nav.isStopped ? 0f : nav.velocity.magnitude;
            float speedFactor = nav.speed > 0.01f ? Mathf.Clamp01(currentSpeed / nav.speed) : 0f;

            float h = 0f;
            float v = 0f;
            bool walking = currentSpeed >= minWalkAnimSpeed || gasFloor > 0.01f;

            if (walking)
            {
                Vector3 targetDir = nav.remainingDistance < agent.FaceDistance
                    ? pos - agent.transform.position
                    : nav.desiredVelocity;

                // desiredVelocity can be ~0 right after un-stopping, so fall back to the next corner
                if (targetDir.sqrMagnitude < 0.001f)
                    targetDir = nav.steeringTarget - agent.transform.position;
                targetDir.y = 0f;

                if (targetDir.sqrMagnitude > 0.001f)
                {
                    Vector3 normTarget = targetDir.normalized;
                    float angle = Vector3.SignedAngle(agent.transform.forward, normTarget, Vector3.up);
                    h = Mathf.Clamp(angle / agent.MaxTurnAngle, -1f, 1f);
                    v = Mathf.Max(0f, Vector3.Dot(agent.transform.forward, normTarget)) * speedFactor;
                }
                v = Mathf.Max(v, gasFloor);
            }

            float motionSpeed = (agent.WalkSpeedMult > 0.001f) ? (currentSpeed / agent.WalkSpeedMult) : 1f;
            motionSpeed = walking ? Mathf.Max(motionSpeed, 0.5f) : 1f;

            agent.Anim.SetFloat(HorizontalHash, h, agent.DampTime, Time.deltaTime);
            agent.Anim.SetFloat(VerticalHash, v, agent.DampTime, Time.deltaTime);
            agent.Anim.SetFloat(MotionSpeedHash, motionSpeed, agent.DampTime, Time.deltaTime);

            yield return null;
        }
    }
}
