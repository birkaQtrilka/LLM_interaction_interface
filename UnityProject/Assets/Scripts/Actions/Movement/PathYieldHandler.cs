using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

public static class PathYieldHandler
{
    public static bool Enabled = true;

    const float CheckInterval = 0.2f;
    const float MaxLookAheadDistance = 8f;
    const float PathBlockPadding = 0.3f;
    const float ClearSpotPadding = 0.45f;
    const float MinFallbackPadding = 0.15f;
    const float MaxVerticalDelta = 1.5f;
    const int DirectionsPerRing = 16;
    static readonly float[] SearchRadii = { 1.0f, 1.6f, 2.3f, 3.2f };

    sealed class YieldState
    {
        public Coroutine routine;
        public Coroutine walkRoutine;
    }

    static readonly Dictionary<NPC, YieldState> activeYields = new();
    static readonly Dictionary<NPC, float> nextCheckTimes = new();
    static readonly Vector3[] walkerCornerBuffer = new Vector3[128];
    static readonly Vector3[] candidateCornerBuffer = new Vector3[128];
    static readonly List<Vector3> evaluatedCandidates = new();
    static NavMeshPath candidatePath;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        activeYields.Clear();
        nextCheckTimes.Clear();
        evaluatedCandidates.Clear();
        candidatePath = null;
    }

    public static bool IsYielding(NPC npc) => npc != null && activeYields.ContainsKey(npc);

    /// <summary>Stops any active path-yield movement on <paramref name="npc"/>.</summary>
    public static void CancelYield(NPC npc)
    {
        if (npc == null || !activeYields.TryGetValue(npc, out YieldState state))
            return;

        activeYields.Remove(npc);

        if (state.walkRoutine != null)
            npc.StopCoroutine(state.walkRoutine);
        if (state.routine != null)
            npc.StopCoroutine(state.routine);

        if (npc.Nav != null && npc.Nav.enabled && npc.Nav.isOnNavMesh)
        {
            npc.Nav.ResetPath();
            npc.Nav.isStopped = false;
        }
    }

    /// <summary>
    /// Checks whether any stationary NPC is blocking <paramref name="walker"/>'s current NavMesh path
    /// and moves eligible blockers to a nearby reachable spot clear of the path.
    /// </summary>
    public static void ClearPathFor(NPC walker, bool forceCheck = false)
    {
        if (!Enabled || walker == null || walker.Nav == null || !walker.Nav.enabled || !walker.Nav.isOnNavMesh)
            return;

        if (!walker.Nav.hasPath || walker.Nav.pathPending || IsYielding(walker))
            return;

        if (!forceCheck)
        {
            if (nextCheckTimes.TryGetValue(walker, out float nextTime) && Time.time < nextTime)
                return;
            nextCheckTimes[walker] = Time.time + CheckInterval;
        }

        PruneDestroyedEntries();

        int cornerCount = walker.Nav.path.GetCornersNonAlloc(walkerCornerBuffer);
        if (cornerCount < 2)
            return;

        NPC[] npcs = Object.FindObjectsByType<NPC>();
        foreach (NPC other in npcs)
        {
            if (!CanYieldNow(walker, other))
                continue;

            if (!IsInPath(walker, other, walkerCornerBuffer, cornerCount, out float distToPath))
                continue;

            if (!TryFindYieldSpot(walker, other, npcs, walkerCornerBuffer, cornerCount, distToPath, out Vector3 yieldSpot))
                continue;

            if (!MovementReservation.TryReserveExact(other, yieldSpot, out Vector3 reservedSpot, matchRadius: 0.25f))
                continue;

            StartYield(other, reservedSpot);
        }
    }

    static bool CanYieldNow(NPC walker, NPC other)
    {
        if (other == null || other == walker || !other.gameObject.activeInHierarchy)
            return false;
        if (!other.CanYieldPath)
            return false;
        if (other.Nav == null || !other.Nav.enabled || !other.Nav.isOnNavMesh)
            return false;
        if (IsYielding(other))
            return false;
        if (other.Hand != null && (other.Hand.State == HandState.Grabbing || other.Hand.State == HandState.Releasing))
            return false;
        if (other.Nav.isStopped || other.Nav.pathPending)
            return false;
        if (other.Nav.hasPath && other.Nav.remainingDistance > other.Nav.stoppingDistance + other.StoppingDistOffset)
            return false;
        return true;
    }

    static bool IsInPath(NPC walker, NPC other, Vector3[] corners, int cornerCount, out float minDist)
    {
        float blockRadius = walker.Nav.radius + other.Nav.radius + PathBlockPadding;
        float footY = other.transform.position.y - other.Nav.baseOffset;
        minDist = MinDistanceToPolylineXZ(other.transform.position, footY, corners, cornerCount, MaxLookAheadDistance);
        return minDist <= blockRadius;
    }

    static bool TryFindYieldSpot(
        NPC walker,
        NPC blocker,
        NPC[] npcs,
        Vector3[] walkerCorners,
        int walkerCornerCount,
        float currentDistToPath,
        out Vector3 bestSpot)
    {
        float desiredClearance = walker.Nav.radius + blocker.Nav.radius + ClearSpotPadding;
        if (TrySearchYieldSpot(walker, blocker, npcs, walkerCorners, walkerCornerCount, desiredClearance, out bestSpot))
            return true;

        float fallbackClearance = Mathf.Max(
            walker.Nav.radius + blocker.Nav.radius + MinFallbackPadding,
            currentDistToPath + 0.25f);
        if (fallbackClearance < desiredClearance)
            return TrySearchYieldSpot(walker, blocker, npcs, walkerCorners, walkerCornerCount, fallbackClearance, out bestSpot);

        bestSpot = default;
        return false;
    }

    static bool TrySearchYieldSpot(
        NPC walker,
        NPC blocker,
        NPC[] npcs,
        Vector3[] walkerCorners,
        int walkerCornerCount,
        float requiredClearance,
        out Vector3 bestSpot)
    {
        bestSpot = default;
        float bestScore = float.MaxValue;
        bool found = false;

        candidatePath ??= new NavMeshPath();
        evaluatedCandidates.Clear();

        Vector3 origin = blocker.transform.position;
        if (NavMesh.SamplePosition(origin, out NavMeshHit originHit, 1.5f, blocker.Nav.areaMask))
            origin = originHit.position;

        float currentDistToWalker = DistanceXZ(blocker.transform.position, walker.transform.position);
        float personalSpace = walker.Nav.radius + blocker.Nav.radius + 0.1f;

        foreach (float radius in SearchRadii)
        {
            for (int i = 0; i < DirectionsPerRing; i++)
            {
                float angle = i * (Mathf.PI * 2f / DirectionsPerRing);
                Vector3 raw = origin + new Vector3(Mathf.Cos(angle) * radius, 0f, Mathf.Sin(angle) * radius);

                if (!NavMesh.SamplePosition(raw, out NavMeshHit hit, 0.75f, blocker.Nav.areaMask))
                    continue;

                Vector3 candidate = hit.position;
                if (IsNearEvaluated(candidate, 0.25f))
                    continue;
                evaluatedCandidates.Add(candidate);

                float distToPath = MinDistanceToPolylineXZ(candidate, candidate.y, walkerCorners, walkerCornerCount, float.PositiveInfinity);
                if (distToPath < requiredClearance)
                    continue;

                if (MovementReservation.IsTaken(blocker, candidate, personalSpace))
                    continue;

                if (IsOccupiedByOtherNPC(walker, blocker, npcs, candidate, personalSpace))
                    continue;

                if (!blocker.Nav.CalculatePath(candidate, candidatePath) || candidatePath.status != NavMeshPathStatus.PathComplete)
                    continue;

                int candCornerCount = candidatePath.GetCornersNonAlloc(candidateCornerBuffer);
                if (candCornerCount < 2)
                    continue;

                float pathLen = PathLength(candidateCornerBuffer, candCornerCount);
                float score = pathLen;

                // Prefer stepping away from the approaching walker rather than toward it.
                float candDistToWalker = DistanceXZ(candidate, walker.transform.position);
                if (candDistToWalker < currentDistToWalker)
                    score += 1.0f;

                float minApproachToWalker = MinDistanceToPolylineXZ(
                    walker.transform.position,
                    walker.transform.position.y - walker.Nav.baseOffset,
                    candidateCornerBuffer,
                    candCornerCount,
                    float.PositiveInfinity);
                if (minApproachToWalker < personalSpace + 0.15f)
                    score += 2.5f;

                if (score < bestScore)
                {
                    bestScore = score;
                    bestSpot = candidate;
                    found = true;
                }
            }
        }

        return found;
    }

    static bool IsNearEvaluated(Vector3 point, float minSpacing)
    {
        float sqr = minSpacing * minSpacing;
        for (int i = 0; i < evaluatedCandidates.Count; i++)
        {
            if ((evaluatedCandidates[i] - point).sqrMagnitude < sqr)
                return true;
        }
        return false;
    }

    static bool IsOccupiedByOtherNPC(NPC walker, NPC blocker, NPC[] npcs, Vector3 point, float minDist)
    {
        float sqr = minDist * minDist;
        foreach (NPC npc in npcs)
        {
            if (npc == null || npc == blocker || npc == walker || !npc.gameObject.activeInHierarchy)
                continue;
            Vector3 d = npc.transform.position - point;
            d.y = 0f;
            if (d.sqrMagnitude < sqr)
                return true;
        }
        return false;
    }

    static float MinDistanceToPolylineXZ(Vector3 point, float pointFootY, Vector3[] corners, int cornerCount, float maxTraverseDist)
    {
        float minDist = float.MaxValue;
        float traversed = 0f;

        for (int i = 0; i < cornerCount - 1; i++)
        {
            Vector3 a = corners[i];
            Vector3 b = corners[i + 1];

            float dx = b.x - a.x;
            float dz = b.z - a.z;
            float segLenSq = dx * dx + dz * dz;
            float segLen = Mathf.Sqrt(segLenSq);

            if (traversed > maxTraverseDist)
                break;

            float maxT = 1f;
            if (!float.IsPositiveInfinity(maxTraverseDist) && segLen > 0.0001f && traversed + segLen > maxTraverseDist)
                maxT = (maxTraverseDist - traversed) / segLen;

            float t = segLenSq > 0.000001f
                ? Mathf.Clamp(((point.x - a.x) * dx + (point.z - a.z) * dz) / segLenSq, 0f, maxT)
                : 0f;

            float cx = a.x + dx * t;
            float cz = a.z + dz * t;
            float cy = Mathf.Lerp(a.y, b.y, t);

            if (Mathf.Abs(pointFootY - cy) <= MaxVerticalDelta)
            {
                float d = Mathf.Sqrt((point.x - cx) * (point.x - cx) + (point.z - cz) * (point.z - cz));
                if (d < minDist)
                    minDist = d;
            }

            traversed += segLen;
        }

        return minDist;
    }

    static float DistanceXZ(Vector3 a, Vector3 b)
    {
        float dx = a.x - b.x;
        float dz = a.z - b.z;
        return Mathf.Sqrt(dx * dx + dz * dz);
    }

    static float PathLength(Vector3[] corners, int count)
    {
        float length = 0f;
        for (int i = 1; i < count; i++)
            length += Vector3.Distance(corners[i - 1], corners[i]);
        return length;
    }

    static void StartYield(NPC blocker, Vector3 destination)
    {
        var state = new YieldState();
        activeYields[blocker] = state;
        state.routine = blocker.StartCoroutine(YieldRoutine(blocker, destination, state));
    }

    static IEnumerator YieldRoutine(NPC blocker, Vector3 destination, YieldState state)
    {
        yield return MovementActions.WalkDirectRoutine(
            blocker,
            destination,
            walk => state.walkRoutine = walk);

        bool arrived = false;
        if (blocker != null && blocker.Nav != null && blocker.Nav.enabled && blocker.Nav.isOnNavMesh)
        {
            arrived = !blocker.Nav.hasPath ||
                      blocker.Nav.remainingDistance <= blocker.Nav.stoppingDistance + blocker.StoppingDistOffset + 0.15f;
            blocker.Nav.ResetPath();
            blocker.Nav.isStopped = false;
        }

        if (!arrived && blocker != null)
            MovementReservation.Release(blocker);

        if (blocker != null && activeYields.TryGetValue(blocker, out YieldState current) && current == state)
            activeYields.Remove(blocker);
    }

    static void PruneDestroyedEntries()
    {
        if (activeYields.Count > 0)
        {
            List<NPC> dead = null;
            foreach (var kv in activeYields)
            {
                if (kv.Key == null)
                    (dead ??= new List<NPC>()).Add(kv.Key);
            }
            if (dead != null)
            {
                for (int i = 0; i < dead.Count; i++)
                    activeYields.Remove(dead[i]);
            }
        }

        if (nextCheckTimes.Count > 0)
        {
            List<NPC> dead = null;
            foreach (var kv in nextCheckTimes)
            {
                if (kv.Key == null)
                    (dead ??= new List<NPC>()).Add(kv.Key);
            }
            if (dead != null)
            {
                for (int i = 0; i < dead.Count; i++)
                    nextCheckTimes.Remove(dead[i]);
            }
        }
    }
}
