using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Lives on the NPC root. Uses a SECOND GrabIK instance (configured for the left arm, with no
/// spine / crouch / twist modules) so it never touches the right hand's HandController or the
/// shared spine/hips rigs.
/// </summary>
public class DoorHandController : MonoBehaviour
{
    [SerializeField] private NPC npc;
    [Tooltip("The GrabIK component set up for the LEFT arm")]
    [SerializeField] private GrabIK leftIK;
    [Tooltip("Only the hand offset values are used. Create a dedicated asset for doors.")]
    [SerializeField] private GrabProfile pushProfile;
    [Tooltip("Optional: faster reach / slower blend-out just for doors. Null = leftIK's own timings.")]
    [SerializeField] private GrabIKTimings doorTimings;

    [Header("Trigger rules")]
    [Tooltip("Start reaching this many seconds BEFORE the spot is in arm reach, so the hand lands as the NPC arrives")]
    [SerializeField] private float reachLeadTime = 0.35f;
    [SerializeField] private float minApproachSpeed = 0.2f;
    [Tooltip("How directly the NPC has to be walking toward the spot (1 = dead on)")]
    [SerializeField, Range(-1f, 1f)] private float minApproachDot = 0.5f;
    [SerializeField] private float perDoorCooldown = 2f;

    [Header("A/B Control")]
    [Tooltip("When true: no IK and no hand animation. The door is pushed as soon as the NPC is close enough. Set by ControlNPCSetup.")]
    [SerializeField] private bool controlMode = false;
    [Tooltip("Control mode: horizontal distance to the door spot at which the door opens (plus the lead distance).")]
    [SerializeField] private float controlPushDistance = 0.9f;

    private readonly Dictionary<DoorLeaf, float> cooldowns = new Dictionary<DoorLeaf, float>();

    public bool IsBusy { get; private set; }
    public bool ControlMode { get => controlMode; set => controlMode = value; }

    private void Reset() => npc = GetComponent<NPC>();

    /// <summary>Called by DoorSensor while this NPC is inside the door's trigger.</summary>
    public bool TryPush(DoorLeaf door)
    {
        if (IsBusy || door == null || !isActiveAndEnabled) return false;
        if (!controlMode && (leftIK == null || pushProfile == null)) return false;
        if (cooldowns.TryGetValue(door, out float until) && Time.time < until) return false;
        if (door.IsOpen) return false;

        Vector3 vel = npc != null && npc.Nav != null ? npc.Nav.velocity : Vector3.zero;
        vel.y = 0f;
        if (vel.magnitude < minApproachSpeed) return false;
        Vector3 travelDir = vel.normalized;

        Transform spot = door.GetSpot(transform.position, travelDir);
        if (spot == null) return false;

        Vector3 toSpot = spot.position - transform.position;
        toSpot.y = 0f;
        if (Vector3.Dot(travelDir, toSpot.normalized) < minApproachDot) return false;

        float lead = vel.magnitude * reachLeadTime;

        if (controlMode)
        {
            if (toSpot.magnitude > controlPushDistance + lead) return false;
            door.Push(spot);
            cooldowns[door] = Time.time + perDoorCooldown;
            return true;
        }

        if (leftIK.GetReachDistance(spot.position) > leftIK.MaxReachDistance + lead) return false;

        StartCoroutine(PushRoutine(door, spot));
        return true;
    }

    private IEnumerator PushRoutine(DoorLeaf door, Transform spot)
    {
        IsBusy = true;
        try
        {
            // The provider is re-evaluated every frame by ReachRoutine, so the hand tracks the spot
            // even if the door is already swinging. Contact callback = the push.
            yield return leftIK.ReachRoutine(
                () => new Pos(spot),
                pushProfile,
                () => door.Push(spot),
                doorTimings);
        }
        finally
        {
            // ReachRoutine blends the arm back to the animation itself, so the hand is released here.
            cooldowns[door] = Time.time + perDoorCooldown;
            IsBusy = false;
        }
    }

    private void OnDisable()
    {
        if (leftIK != null) leftIK.CancelReach();
        IsBusy = false;
    }
}