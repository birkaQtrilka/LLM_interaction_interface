using UnityEngine;

/// <summary>
/// Goes on the MOVING part of the door (the leaf). Needs a Rigidbody + HingeJoint.
/// Grab spots: the blue (forward) axis of each spot is the direction the hand pushes.
/// Make one spot on each face of the door, both pointing "through" the door.
/// </summary>
[RequireComponent(typeof(Rigidbody), typeof(HingeJoint))]
public class DoorLeaf : MonoBehaviour
{
    [Header("Grab spots (forward axis = push direction)")]
    [SerializeField] private Transform[] grabSpots;
    [Tooltip("A spot is only used if its push direction is within this angle of the NPC's travel direction")]
    [SerializeField, Range(10f, 89f)] private float maxApproachAngle = 70f;

    [Header("Push")]
    [Tooltip("Instant kick (N*s) applied at the grab spot on contact")]
    [SerializeField] private float pushImpulse = 3f;
    [Tooltip("Sustained force (N) applied at the grab spot after contact")]
    [SerializeField] private float pushForce = 60f;
    [SerializeField] private float pushDuration = 0.5f;
    [Tooltip("Door counts as already open past this angle, NPCs won't push it again")]
    [SerializeField] private float openAngleThreshold = 20f;

    [Header("Spring (applied in Awake)")]
    [SerializeField] private bool configureHingeOnAwake = true;
    [SerializeField] private float spring = 40f;
    [SerializeField] private float damper = 8f;
    [SerializeField] private float maxOpenAngle = 100f;

    private Rigidbody rb;
    private HingeJoint hinge;
    private Transform activeSpot;
    private float pushTimeLeft;

    public bool IsOpen => hinge != null && Mathf.Abs(hinge.angle) > openAngleThreshold;
    public float Angle => hinge != null ? hinge.angle : 0f;

    private void Awake()
    {
        rb = GetComponent<Rigidbody>();
        hinge = GetComponent<HingeJoint>();
        rb.interpolation = RigidbodyInterpolation.Interpolate;
        if (configureHingeOnAwake) ConfigureHinge();
    }

    [ContextMenu("Apply spring settings now")]
    private void ConfigureHinge()
    {
        if (hinge == null) hinge = GetComponent<HingeJoint>();

        hinge.useSpring = true;
        JointSpring s = hinge.spring;
        s.spring = spring;
        s.damper = damper;
        s.targetPosition = 0f;          // 0 = the angle the door had when the scene started (closed)
        hinge.spring = s;

        hinge.useLimits = true;
        JointLimits l = hinge.limits;
        l.min = -maxOpenAngle;          // swings both ways so NPCs can pass from either side
        l.max = maxOpenAngle;
        l.bounciness = 0f;
        hinge.limits = l;
    }

    /// <summary>Picks the grab spot that pushes roughly in the NPC's travel direction, nearest first.</summary>
    public Transform GetSpot(Vector3 fromPosition, Vector3 travelDirection)
    {
        travelDirection.y = 0f;
        if (grabSpots == null || travelDirection.sqrMagnitude < 0.0001f) return null;
        travelDirection.Normalize();
        float minDot = Mathf.Cos(maxApproachAngle * Mathf.Deg2Rad);

        Transform best = null;
        float bestDist = float.MaxValue;
        foreach (Transform s in grabSpots)
        {
            if (s == null) continue;
            Vector3 push = s.forward; push.y = 0f;
            if (push.sqrMagnitude < 0.0001f || Vector3.Dot(push.normalized, travelDirection) < minDot) continue;

            float d = (s.position - fromPosition).sqrMagnitude;
            if (d < bestDist) { bestDist = d; best = s; }
        }
        return best;
    }

    /// <summary>Called by DoorHandController at the moment the hand touches the spot.</summary>
    public void Push(Transform spot)
    {
        if (spot == null) return;
        activeSpot = spot;
        pushTimeLeft = pushDuration;

        Vector3 dir = Vector3.ProjectOnPlane(spot.forward, Vector3.up).normalized;
        rb.WakeUp();
        rb.AddForceAtPosition(dir * pushImpulse, spot.position, ForceMode.Impulse);
    }

    private void FixedUpdate()
    {
        if (pushTimeLeft <= 0f || activeSpot == null) return;
        pushTimeLeft -= Time.fixedDeltaTime;

        Vector3 dir = Vector3.ProjectOnPlane(activeSpot.forward, Vector3.up).normalized;
        rb.AddForceAtPosition(dir * pushForce, activeSpot.position, ForceMode.Force);
    }

    private void OnDrawGizmosSelected()
    {
        if (grabSpots == null) return;
        Gizmos.color = Color.magenta;
        foreach (Transform s in grabSpots)
        {
            if (s == null) continue;
            Gizmos.DrawWireSphere(s.position, 0.05f);
            Gizmos.DrawRay(s.position, s.forward * 0.4f);
        }
    }
}
