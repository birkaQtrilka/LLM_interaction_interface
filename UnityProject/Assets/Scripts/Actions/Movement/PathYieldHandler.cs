using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.AI;

public static class PathYieldHandler
{
    public static bool Enabled = true;

    const float CheckInterval = 0.2f;
    const float PathBlockPadding = 0.3f;
    const float ClearSpotPadding = 0.45f;
    const float MinFallbackPadding = 0.15f;
    const float MaxVerticalDelta = 1.5f;
    const int DirectionsPerRing = 16;

    const float MinLookAheadDistance = 6f;
    const float LookAheadSeconds = 3.5f;      // how many seconds of walking we look ahead
    const float TowardWalkerPenalty = 4f;     // cost per metre the blocker walks toward the walker
    const float CorridorSampleSpacing = 0.4f;
    static readonly float[] ExtraRadii = { 0f, 0.3f, 0.6f, 1.0f, 1.5f, 2.2f };

    static float LookAheadFor(NPC walker) =>
        Mathf.Max(MinLookAheadDistance, walker.Nav.speed * LookAheadSeconds);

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
            if (other == null || other == walker || other.Nav == null)
                continue;

            if (!IsInPath(walker, other, walkerCornerBuffer, cornerCount, out float distToPath))
                continue;

            if (!CanYieldNow(walker, other))
                continue;

            if (!TryFindYieldSpot(walker, other, npcs, walkerCornerBuffer, cornerCount, distToPath, out Vector3 yieldSpot))
            {
                Debug.Log($"[PathYield] {other.name}: no yield spot found", other);   // temporary
                continue;
            }

            if (!MovementReservation.TryReserveExact(other, yieldSpot, out Vector3 reservedSpot, matchRadius: 0.25f))
            {
                Debug.Log($"[PathYield] {other.name}: reservation failed", other);    // temporary
                continue;
            }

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
        minDist = MinDistanceToPolylineXZ(other.transform.position, footY, corners, cornerCount, LookAheadFor(walker));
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
        if (TrySearchYieldSpot(walker, blocker, npcs, walkerCorners, walkerCornerCount, desiredClearance, currentDistToPath, out bestSpot))
            return true;

        float fallbackClearance = Mathf.Max(
            walker.Nav.radius + blocker.Nav.radius + MinFallbackPadding,
            currentDistToPath + 0.25f);
        if (fallbackClearance < desiredClearance)
            return TrySearchYieldSpot(walker, blocker, npcs, walkerCorners, walkerCornerCount, fallbackClearance, currentDistToPath, out bestSpot);

        bestSpot = default;
        return false;
    }

    static bool TrySearchYieldSpot(
    NPC walker, NPC blocker, NPC[] npcs,
    Vector3[] walkerCorners, int walkerCornerCount,
    float requiredClearance, float currentDistToPath,
    out Vector3 bestSpot)
    {
        candidatePath ??= new NavMeshPath();
        evaluatedCandidates.Clear();

        // Same window for "am I blocking" and "is this spot clear"
        float window = LookAheadFor(walker) + 2f;

        Vector3 origin = blocker.transform.position;
        if (NavMesh.SamplePosition(origin, out NavMeshHit originHit, 1.5f, blocker.Nav.areaMask))
            origin = originHit.position;

        // Where the walker passes the blocker, and which way it is heading there
        ClosestPointOnPolylineXZ(origin, walkerCorners, walkerCornerCount, window, out Vector3 foot, out Vector3 pathDir);
        Vector3 side = new Vector3(-pathDir.z, 0f, pathDir.x);

        float blockRadius = walker.Nav.radius + blocker.Nav.radius + PathBlockPadding;
        float corridorRadius = Mathf.Min(blockRadius, requiredClearance - 0.02f);
        float personalSpace = walker.Nav.radius + blocker.Nav.radius + 0.1f;

        float bestScore = float.MaxValue;
        Vector3 best = default;
        bool found = false;

        void Evaluate(Vector3 raw)
        {
            if (!NavMesh.SamplePosition(raw, out NavMeshHit hit, 0.75f, blocker.Nav.areaMask))
                return;

            Vector3 candidate = hit.position;
            if (IsNearEvaluated(candidate, 0.25f))
                return;
            evaluatedCandidates.Add(candidate);

            if (MinDistanceToPolylineXZ(candidate, candidate.y, walkerCorners, walkerCornerCount, window) < requiredClearance)
                return;

            // Cheap lower bound on the final score, so we skip CalculatePath for hopeless candidates
            Vector3 disp = candidate - origin;
            disp.y = 0f;
            float lowerBound = disp.magnitude + TowardWalkerPenalty * Mathf.Max(0f, -Vector3.Dot(disp, pathDir));
            if (lowerBound >= bestScore)
                return;

            if (MovementReservation.IsTaken(blocker, candidate, personalSpace))
                return;
            if (IsOccupiedByOtherNPC(walker, blocker, npcs, candidate, personalSpace))
                return;

            if (!blocker.Nav.CalculatePath(candidate, candidatePath) || candidatePath.status != NavMeshPathStatus.PathComplete)
                return;

            int n = candidatePath.GetCornersNonAlloc(candidateCornerBuffer);
            if (n < 2)
                return;

            // Never route back through the walker's corridor
            if (PathReentersCorridor(candidateCornerBuffer, n, walkerCorners, walkerCornerCount, corridorRadius, window))
                return;

            float score = PathLength(candidateCornerBuffer, n);

            // Penalise how far the blocker goes toward the walker (against the walker's travel direction)
            float maxToward = 0f;
            for (int c = 1; c < n; c++)
            {
                Vector3 d = candidateCornerBuffer[c] - origin;
                d.y = 0f;
                maxToward = Mathf.Max(maxToward, -Vector3.Dot(d, pathDir));
            }
            score += TowardWalkerPenalty * maxToward;

            if (score < bestScore)
            {
                bestScore = score;
                best = candidate;
                found = true;
            }
        }

        // Exact sidestep, straight off the path
        float target = requiredClearance + 0.05f;
        Evaluate(foot + side * target);
        Evaluate(foot - side * target);

        // Rings start at the minimum useful distance and grow in small steps
        float needed = Mathf.Max(0.4f, requiredClearance - currentDistToPath);
        foreach (float extra in ExtraRadii)
        {
            float radius = needed + extra;
            for (int i = 0; i < DirectionsPerRing; i++)
            {
                float angle = i * (Mathf.PI * 2f / DirectionsPerRing);
                Evaluate(origin + new Vector3(Mathf.Cos(angle) * radius, 0f, Mathf.Sin(angle) * radius));
            }
        }

        bestSpot = best;
        return found;
    }

    static void ClosestPointOnPolylineXZ(Vector3 point, Vector3[] corners, int count, float maxTraverseDist,
    out Vector3 closest, out Vector3 direction)
    {
        closest = corners[0];
        direction = Vector3.forward;
        float best = float.MaxValue;
        float traversed = 0f;

        for (int i = 0; i < count - 1 && traversed <= maxTraverseDist; i++)
        {
            Vector3 a = corners[i], b = corners[i + 1];
            float dx = b.x - a.x, dz = b.z - a.z;
            float lenSq = dx * dx + dz * dz;
            if (lenSq < 1e-6f) continue;

            float t = Mathf.Clamp01(((point.x - a.x) * dx + (point.z - a.z) * dz) / lenSq);
            float cx = a.x + dx * t, cz = a.z + dz * t;
            float d = (point.x - cx) * (point.x - cx) + (point.z - cz) * (point.z - cz);
            if (d < best)
            {
                best = d;
                closest = new Vector3(cx, Mathf.Lerp(a.y, b.y, t), cz);
                float inv = 1f / Mathf.Sqrt(lenSq);
                direction = new Vector3(dx * inv, 0f, dz * inv);   // direction the walker travels here
            }
            traversed += Mathf.Sqrt(lenSq);
        }
    }

    // True if the blocker's route leaves the walker's corridor and then comes back into it.
    // The start is ignored, because the blocker begins inside the corridor.
    static bool PathReentersCorridor(Vector3[] pathCorners, int pathCount, Vector3[] walkerCorners,
        int walkerCount, float corridorRadius, float window)
    {
        bool left = false;
        for (int i = 0; i < pathCount - 1; i++)
        {
            Vector3 a = pathCorners[i], b = pathCorners[i + 1];
            int steps = Mathf.Max(1, Mathf.CeilToInt(Vector3.Distance(a, b) / CorridorSampleSpacing));
            for (int s = (i == 0 ? 0 : 1); s <= steps; s++)
            {
                Vector3 p = Vector3.Lerp(a, b, (float)s / steps);
                float d = MinDistanceToPolylineXZ(p, p.y, walkerCorners, walkerCount, window);
                if (d > corridorRadius) left = true;
                else if (left) return true;
            }
        }
        return false;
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
        if (blocker == null) yield break;

        if (blocker.Nav != null && blocker.Nav.enabled && blocker.Nav.isOnNavMesh)
        {
            arrived = !blocker.Nav.hasPath ||
                      blocker.Nav.remainingDistance <= blocker.Nav.stoppingDistance + blocker.StoppingDistOffset + 0.15f;
            blocker.Nav.ResetPath();
            blocker.Nav.isStopped = false;
        }

        if (!arrived)
            MovementReservation.Release(blocker);

        if (activeYields.TryGetValue(blocker, out YieldState current) && current == state)
            activeYields.Remove(blocker);
        if(blocker.Interest != null) MovementActions.StartTurnOrLook(blocker, () => blocker.Interest.transform.position, .5f);
        // Face the interest point instead of whatever direction the walk ended in
        //if ( && blocker.Interest != null)
        //blocker.Interest.FaceInterest();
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
