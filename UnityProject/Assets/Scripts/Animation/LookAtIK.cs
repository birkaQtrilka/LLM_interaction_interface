using System.Collections;
using UnityEngine;
using UnityEngine.Animations.Rigging;

public class LookAtIK : MonoBehaviour
{
    [SerializeField] private Rig aimConstraint;
    [Tooltip("Optional head pivot. Auto-fills from the last MultiAimConstraint's constrainedObject if left empty.")]
    [SerializeField] private Transform headPivot;
    [Tooltip("Character root whose blue (+Z) arrow faces forward and green (+Y) arrow faces up.")]
    [SerializeField] private Transform bodyTransform;

    private LookProfile profile;
    private Vector2 yawLimits;    // runtime copies, may be overridden by constraints
    private Vector2 pitchLimits;

    private Coroutine weightRoutine;
    private float weightGoal = -1f;
    private Transform floater;

    private Vector3 currentDir = Vector3.forward;
    private Vector3 lastValidTargetDir = Vector3.forward;
    private float behindYawSign = 1f;
    private Transform neckParent;
    private Quaternion neckToBodyRest = Quaternion.identity;

    [SerializeField] private bool controlMode;

    /// <summary>A/B control: the head never looks at anything and the aim rig stays at weight 0.</summary>
    public bool ControlMode
    {
        get => controlMode;
        set
        {
            controlMode = value;
            if (!value) return;
            if (weightRoutine != null) { StopCoroutine(weightRoutine); weightRoutine = null; }
            weightGoal = 0f;
            if (aimConstraint != null) aimConstraint.weight = 0f;
        }
    }

    private void Awake()
    {
        var npc = GetComponentInParent<NPC>();
        profile = npc != null ? npc.LookProfile : null;
        if (profile == null)
        {
            Debug.LogWarning($"{name}: no LookProfile found on NPC, using defaults.", this);
            profile = ScriptableObject.CreateInstance<LookProfile>();
        }

        yawLimits = profile.YawLimits;
        pitchLimits = profile.PitchLimits;

        EnsureFloaterExists();
    }

    private void EnsureFloaterExists()
    {
        if (controlMode || floater != null) return;

        string floaterName = $"LookAtFloater_{gameObject.name}";
        var go = new GameObject(floaterName);
        floater = go.transform;
        floater.position = transform.position + transform.forward * profile.FloaterDistance;

        if (aimConstraint != null)
        {
            var aims = aimConstraint.GetComponentsInChildren<MultiAimConstraint>();
            foreach (var aim in aims)
            {
                var sources = aim.data.sourceObjects;

                bool alreadyPresent = false;
                for (int i = 0; i < sources.Count; i++)
                {
                    if (sources.GetTransform(i) == floater)
                    {
                        alreadyPresent = true;
                        break;
                    }
                }

                if (!alreadyPresent)
                {
                    sources.Add(new WeightedTransform(floater, 1f));
                    aim.data.sourceObjects = sources;
                }
            }

            if (profile.ReadLimitsFromConstraints)
                ReadLimits(aims);

            if (headPivot == null)
            {
                for (int i = aims.Length - 1; i >= 0; i--)
                {
                    if (aims[i].data.constrainedObject != null)
                    {
                        headPivot = aims[i].data.constrainedObject;
                        break;
                    }
                }
            }

            var rigBuilder = GetComponentInParent<RigBuilder>();
            if (bodyTransform == null)
                bodyTransform = rigBuilder != null ? rigBuilder.transform : transform;

            CaptureNeckReference();

            if (rigBuilder != null)
                rigBuilder.Build();
        }
        else if (bodyTransform == null)
        {
            bodyTransform = transform;
        }

        CaptureNeckReference();

        lastValidTargetDir = bodyTransform.forward;
        currentDir = bodyTransform.forward;
    }

    // Captures the rest relationship between headPivot's parent (e.g. neck_02) and bodyTransform so
    // look clamping works in any bone axis convention (including imported MetaHuman skeletons).
    private void CaptureNeckReference()
    {
        if (neckParent != null || headPivot == null || bodyTransform == null) return;
        Transform parent = headPivot.parent;
        if (parent == null || parent == bodyTransform) return;

        neckParent = parent;
        neckToBodyRest = Quaternion.Inverse(bodyTransform.rotation) * neckParent.rotation;
    }

    private Vector3 currentLocal = Vector3.forward;

    public void SetTarget(Vector3 pos)
    {
        if (controlMode) return;
        EnsureFloaterExists();
        Transform refT = bodyTransform != null ? bodyTransform : transform;

        Vector3 origin = headPivot != null ? headPivot.position : transform.position;
        Vector3 toTarget = pos - origin;
        float dist = toTarget.magnitude;
        Vector3 rawTargetDir = dist > 0.35f ? toTarget / dist : lastValidTargetDir;
        lastValidTargetDir = rawTargetDir;

        Vector3 targetLocal = ClampLocal(refT.InverseTransformDirection(rawTargetDir), true);
        targetLocal = ClampToNeck(targetLocal, refT, false);

        bool snap = aimConstraint == null || aimConstraint.weight < 0.005f;
        if (snap)
        {
            currentLocal = targetLocal;
            PlaceFloater(origin, refT);
            return;
        }

        float smoothTime = profile.TargetSmoothTime;
        float smoothT = smoothTime > 0.001f ? 1f - Mathf.Exp(-Time.deltaTime / smoothTime) : 1f;
        Vector3 desired = Vector3.Slerp(currentLocal, targetLocal, smoothT).normalized;

        float maxTurnSpeed = profile.MaxTurnSpeed;
        currentLocal = maxTurnSpeed > 0f
            ? Vector3.RotateTowards(currentLocal, desired, maxTurnSpeed * Mathf.Deg2Rad * Time.deltaTime, 0f).normalized
            : desired;

        currentLocal = ClampLocal(currentLocal, false);
        currentLocal = ClampToNeck(currentLocal, refT, false);
        PlaceFloater(origin, refT);
    }

    // Clamps a body-space look direction relative to the live neck bone so additive posture/ticks
    // on the spine and neck cannot stack with LookAtIK and over-bend the neck_02 -> head joint.
    private Vector3 ClampToNeck(Vector3 bodyDir, Transform refT, bool updateHysteresis)
    {
        if (neckParent == null || bodyDir.sqrMagnitude < 0.0001f) return bodyDir;

        Vector3 worldDir = refT.TransformDirection(bodyDir);
        Vector3 neckLocal = Quaternion.Inverse(neckParent.rotation) * worldDir;
        Vector3 neckRel = neckToBodyRest * neckLocal;

        Vector3 clampedRel = ClampLocal(neckRel, updateHysteresis);

        Vector3 clampedWorld = neckParent.rotation * (Quaternion.Inverse(neckToBodyRest) * clampedRel);
        Vector3 result = refT.InverseTransformDirection(clampedWorld);
        return result.sqrMagnitude > 0.0001f ? result.normalized : bodyDir;
    }

    private void PlaceFloater(Vector3 origin, Transform refT)
        => floater.position = origin + refT.TransformDirection(currentLocal) * profile.FloaterDistance;

    private void ReadLimits(MultiAimConstraint[] aims)
    {
        foreach (var aim in aims)
        {
            var d = aim.data;
            int axisCount = (d.constrainedXAxis ? 1 : 0) + (d.constrainedYAxis ? 1 : 0) + (d.constrainedZAxis ? 1 : 0);
            if (axisCount != 1) continue; // Multi-axis constraint: rely on Inspector yawLimits/pitchLimits

            Vector3 constrainedAxis = d.constrainedXAxis ? Vector3.right
                                    : d.constrainedYAxis ? Vector3.up
                                    : Vector3.forward;

            Vector3 aimVec = AxisToVector(d.aimAxis);
            Vector3 upVec = AxisToVector(d.upAxis);
            Vector3 rightVec = Vector3.Cross(upVec, aimVec);

            // Rotating around local Up = Yaw; rotating around local Right = Pitch
            if (Mathf.Abs(Vector3.Dot(constrainedAxis, upVec)) > 0.9f)
                yawLimits = d.limits;
            else if (Mathf.Abs(Vector3.Dot(constrainedAxis, rightVec)) > 0.9f)
                pitchLimits = d.limits;
        }
    }

    private static Vector3 AxisToVector(MultiAimConstraintData.Axis axis) => axis switch
    {
        MultiAimConstraintData.Axis.X => Vector3.right,
        MultiAimConstraintData.Axis.X_NEG => Vector3.left,
        MultiAimConstraintData.Axis.Y => Vector3.up,
        MultiAimConstraintData.Axis.Y_NEG => Vector3.down,
        MultiAimConstraintData.Axis.Z => Vector3.forward,
        MultiAimConstraintData.Axis.Z_NEG => Vector3.back,
        _ => Vector3.forward
    };

    private void OnDestroy()
    {
        if (floater != null && floater.gameObject != null)
            Destroy(floater.gameObject);
    }

    private Vector3 ClampLocal(Vector3 local, bool updateHysteresis)
    {
        float yaw = Mathf.Atan2(local.x, local.z) * Mathf.Rad2Deg;
        float horiz = Mathf.Sqrt(local.x * local.x + local.z * local.z);
        float pitch = Mathf.Atan2(local.y, horiz) * Mathf.Rad2Deg;

        // Keep strictly inside the front hemisphere so Slerp never crosses the +/-180 back seam
        float minYaw = Mathf.Max(-89f, yawLimits.x);
        float maxYaw = Mathf.Min(89f, yawLimits.y);
        float minPitch = Mathf.Max(-85f, pitchLimits.x);
        float maxPitch = Mathf.Min(85f, pitchLimits.y);

        if (updateHysteresis)
        {
            if (Mathf.Abs(yaw) > 155f)
            {
                yaw = behindYawSign >= 0f ? maxYaw : minYaw;
            }
            else
            {
                if (Mathf.Abs(yaw) > 5f)
                    behindYawSign = Mathf.Sign(yaw);

                yaw = Mathf.Clamp(yaw, minYaw, maxYaw);
            }
        }
        else
        {
            yaw = Mathf.Clamp(yaw, minYaw, maxYaw);
        }

        pitch = Mathf.Clamp(pitch, minPitch, maxPitch);

        float yawRad = yaw * Mathf.Deg2Rad;
        float pitchRad = pitch * Mathf.Deg2Rad;
        float cosPitch = Mathf.Cos(pitchRad);

        Vector3 clampedLocal = new Vector3(
            Mathf.Sin(yawRad) * cosPitch,
            Mathf.Sin(pitchRad),
            Mathf.Cos(yawRad) * cosPitch
        );

        return clampedLocal;
    }

    public void Engage(float duration, AnimationCurve curve) => BlendTo(1f, duration, curve);
    public void Disengage(float duration, AnimationCurve curve) => BlendTo(0f, duration, curve);

    private void LateUpdate()
    {
        if (aimConstraint == null) return;
        if (weightRoutine == null && weightGoal >= 0f)
            aimConstraint.weight = weightGoal;

        // Keep the floater clamped to the current neck orientation (covers ticks and Disengage blend-out).
        if (aimConstraint.weight > 0.005f && floater != null && neckParent != null)
        {
            Transform refT = bodyTransform != null ? bodyTransform : transform;
            Vector3 origin = headPivot != null ? headPivot.position : transform.position;
            currentLocal = ClampToNeck(ClampLocal(currentLocal, false), refT, false);
            PlaceFloater(origin, refT);
        }
    }

    private void BlendTo(float goal, float duration, AnimationCurve curve)
    {
        if (controlMode) return;
        bool atGoal = aimConstraint == null || Mathf.Approximately(aimConstraint.weight, goal);
        if (Mathf.Approximately(weightGoal, goal) && atGoal) return;

        weightGoal = goal;
        if (weightRoutine != null) StopCoroutine(weightRoutine);
        weightRoutine = StartCoroutine(BlendRoutine(goal, Mathf.Max(0.01f, duration), curve));
    }

    private IEnumerator BlendRoutine(float goal, float duration, AnimationCurve curve)
    {
        if (aimConstraint == null) yield break;
        float start = aimConstraint.weight, elapsed = 0f;
        while (elapsed < duration)
        {
            elapsed += Time.deltaTime;
            float k = Mathf.Clamp01(elapsed / duration);
            float t = curve != null ? curve.Evaluate(k) : k;
            aimConstraint.weight = Mathf.Lerp(start, goal, t);
            yield return null;
        }
        aimConstraint.weight = goal;
        weightRoutine = null;
    }
}