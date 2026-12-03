using System;
using System.Collections;
using UnityEngine;
using UnityEngine.Animations.Rigging;

public class GrabIK : MonoBehaviour
{
    [Header("Rig References")]
    [SerializeField] private Rig armRig;
    [SerializeField] private Transform handTarget;
    [SerializeField] private Transform elbowHint;
    [SerializeField] private Animator reachAnimator;
    [Tooltip("Furthest the hand target may be from the shoulder, as a fraction of the arm bone length. A fully straight arm leaves the two-bone IK no bend direction and the hint flips the arm")]
    [SerializeField, Range(0.8f, 1f)] private float maxArmStretch = 0.97f;

    [Header("Timings")]
    [SerializeField] private GrabIKTimings timings;

    [Header("Bones")]
    [SerializeField] private Transform upperArm;
    [SerializeField] private Transform forearm;
    [SerializeField] public Transform hand;
    [SerializeField] private Transform holdPoint;

    [Header("IK Modules")]
    [SerializeField] private GrabIKSpineSettings spine = new GrabIKSpineSettings();
    [SerializeField] private GrabIKCrouchSettings crouch = new GrabIKCrouchSettings();
    [SerializeField] private GrabIKTwistSettings twist = new GrabIKTwistSettings();

    [Header("Debug")]
    [SerializeField] private bool gizmos;
    [SerializeField] private Vector3 handForward;
    [SerializeField] private Vector3 handUp;

    // State properties
    public float AppliedCrouchDepth => appliedCrouchDepth;
    public float LeanWeight => leanWeight;
    public float RequestedLeanWeight => requestedLeanWeight;
    public bool CrouchAuthorized => crouchAuthorized;
    public float ContactError { get; private set; }
    public bool IsReaching => isGrabbing;
    /// <summary>True while an action reach or a gesture drives this arm</summary>
    public bool ArmInUse => isGrabbing || gestureActive;
    public Transform UpperArm => upperArm;
    public float ArmLength => armLength > 0f ? armLength :
        (upperArm != null && forearm != null && hand != null
            ? Vector3.Distance(upperArm.position, forearm.position)
                + Vector3.Distance(forearm.position, hand.position) + spine.armLengthOffset : 0f);
    public float EffectiveArmLength => Mathf.Max(0.01f, ArmLength - spine.overshoot);
    public float MaxReachDistance => EffectiveArmLength + (HasSpineLean ? Mathf.Max(0f, spine.reachBonus) : 0f) + Mathf.Max(0f, crouch.reachMargin);
    public float MaxCrouchDepth => (crouch.rig != null && (hips != null || (crouch.hipsOverride != null && crouch.hipsOverride.data.constrainedObject != null)))
        ? Mathf.Max(0f, crouch.maxDepth) : 0f;

    public float GetReachDistance(Vector3 targetPos)
    {
        if (upperArm == null) return float.PositiveInfinity;
        Vector3 shoulder = upperArm.position;
        float dy = targetPos.y - shoulder.y;
        if (dy < 0f)
            dy = Mathf.Min(0f, dy + MaxCrouchDepth);

        float dx = targetPos.x - shoulder.x;
        float dz = targetPos.z - shoulder.z;
        return Mathf.Sqrt(dx * dx + dy * dy + dz * dz);
    }

    public bool IsWithinReach(Vector3 targetPos)
    {
        if (upperArm == null) return false;
        return GetReachDistance(targetPos) <= MaxReachDistance;
    }
    public float SpineLeanAngle
    {
        get
        {
            var top = TopLink;
            return top != null && top.neutralAim.sqrMagnitude > 0.001f
                ? Vector3.Angle(top.neutralAim, top.Bone.TransformDirection(top.axis)) : 0f;
        }
    }

    // Internal State
    private float twistWeight, armLength, chainLength, leanWeight, sampledLeanWeight, requestedLeanWeight, appliedCrouchDepth;
    private int sampleFrame = -1, stableLeanFrames, reachVersion;
    private bool reachClampWarned;
    private bool isGrabbing, gestureActive, resolvingPosture, crouchAuthorized, feetPlanted, hintsCaptured;
    private bool extraLeanRequired, crouchTargetValid, crouchTargetConverged, leanDecided;
    private float crouchProgress, crouchTargetDepth;
    private Vector3 sampledShoulder, sampledLeanShoulder, previousLeanShoulder, postureTarget, reachStartPosition, spineAimDirection;
    private Quaternion reachStartRotation;
    private Vector3 leftHintLocal, rightHintLocal, elbowOffsetFromShoulder;
    private Vector3 leftPlantPos, rightPlantPos;
    private Quaternion leftPlantRot, rightPlantRot;
    private Transform hips;
    private AnimatorCullingMode previousCullingMode;

    private void Awake()
    {
        if(reachAnimator == null) Debug.LogWarning("GrabIK: reachAnimator not assigned, IK will not animate during reach.", this);
        if (timings == null)
        {
            Debug.LogWarning("GrabIK: no GrabIKTimings assigned, using defaults.", this);
            timings = ScriptableObject.CreateInstance<GrabIKTimings>();
        }

        armLength = upperArm != null && forearm != null && hand != null
            ? Vector3.Distance(upperArm.position, forearm.position)
                + Vector3.Distance(forearm.position, hand.position) + spine.armLengthOffset : 0f;
        // The real bone length, without armLengthOffset, because the IK solver works on the real bones
        chainLength = upperArm != null && forearm != null && hand != null
            ? Vector3.Distance(upperArm.position, forearm.position) + Vector3.Distance(forearm.position, hand.position) : 0f;

        if (armRig != null) armRig.weight = 0f;
        SetLeanWeight(0f);
        if (twist.chestConstraint != null) twist.chestConstraint.weight = 0f;
        if (crouch.hipsOverride != null) hips = crouch.hipsOverride.data.constrainedObject;

        if (crouch.hintAnchor == null) crouch.hintAnchor = transform.root;
        if (crouch.leftKneeHint != null) leftHintLocal = crouch.hintAnchor.InverseTransformPoint(crouch.leftKneeHint.position);
        if (crouch.rightKneeHint != null) rightHintLocal = crouch.hintAnchor.InverseTransformPoint(crouch.rightKneeHint.position);

        if (elbowHint != null && upperArm != null)
            elbowOffsetFromShoulder = crouch.hintAnchor.InverseTransformDirection(elbowHint.position - upperArm.position);

        hintsCaptured = true;
        SetCrouch(0f, 0f);
    }

    // Keeps the arm slightly bent so the elbow keeps following the hint
    // ContactError still measures against the real target, so an unreachable item shows up there too
    private Vector3 ClampToReach(Vector3 target)
    {
        float maxDistance = chainLength * maxArmStretch;
        Vector3 fromShoulder = target - upperArm.position;
        if (fromShoulder.magnitude <= maxDistance) return target;

        if (!reachClampWarned)
        {
            reachClampWarned = true;
            Debug.LogWarning($"{name}: reach target is {fromShoulder.magnitude:0.00} m from the shoulder, the arm reaches {maxDistance:0.00} m. The hand stops short", this);
        }
        return upperArm.position + fromShoulder.normalized * maxDistance;
    }

    public Pos GetCurrentHandPose()
    {
        hand.GetPositionAndRotation(out Vector3 p, out Quaternion r);
        return new Pos(p, r);
    }

    // Kinematic utility designed specifically for pointing logic
    public Pos CalculatePointPose(Vector3 targetPosition, float distanceOffset = 0.1f)
    {
        Vector3 shoulderPos = upperArm.position;
        Vector3 targetDir = (targetPosition - shoulderPos).normalized;
        Quaternion targetRot = GetHandRotationFacing(targetDir, Vector3.up);

        float currentArmLength = Vector3.Distance(shoulderPos, hand.position);
        Vector3 targetPos = shoulderPos + targetDir * (currentArmLength - distanceOffset);

        return new Pos(targetPos, targetRot);
    }

    private void Update()
    {
        if (hintsCaptured)
        {
            if (crouch.leftKneeHint != null) crouch.leftKneeHint.position = crouch.hintAnchor.TransformPoint(leftHintLocal);
            if (crouch.rightKneeHint != null) crouch.rightKneeHint.position = crouch.hintAnchor.TransformPoint(rightHintLocal);
            if (elbowHint != null && upperArm != null)
                elbowHint.position = upperArm.position + crouch.hintAnchor.TransformDirection(elbowOffsetFromShoulder);
        }

        if (feetPlanted)
        {
            if (crouch.leftFootTarget != null) crouch.leftFootTarget.SetPositionAndRotation(leftPlantPos, leftPlantRot);
            if (crouch.rightFootTarget != null) crouch.rightFootTarget.SetPositionAndRotation(rightPlantPos, rightPlantRot);
        }
    }

    private void LateUpdate()
    {
        if (!isGrabbing || upperArm == null) return;
        sampledShoulder = upperArm.position;
        Vector3 crouchOffset = Vector3.zero;

        if (crouch.hipsOverride != null && hips != null && crouch.rig != null)
            crouchOffset = hips.TransformDirection(crouch.hipsOverride.data.position)
                * crouch.hipsOverride.data.positionWeight * crouch.hipsOverride.weight * crouch.rig.weight;

        sampledLeanShoulder = sampledShoulder - crouchOffset;
        sampledLeanWeight = HasSpineLean ? leanWeight : 0f;
        bool leanEvaluated = !HasSpineLean || sampledLeanWeight >= requestedLeanWeight - 0.001f;

        stableLeanFrames = leanEvaluated && sampleFrame >= 0
            && Vector3.Distance(sampledLeanShoulder, previousLeanShoulder) <= spine.settleTolerance
            ? stableLeanFrames + 1 : 0;

        previousLeanShoulder = sampledLeanShoulder;
        sampleFrame = Time.frameCount;
        UpdateSpineAim();
    }

    private bool LeanSettled => !HasSpineLean || (leanDecided && stableLeanFrames >= 2);
    private bool CrouchInProgress => crouchAuthorized && crouchTargetDepth > 0f
        && (crouchProgress < 1f || !crouchTargetConverged || !LeanSettled);

    private void UpdateReachPosture(float progress)
    {
        float leanProgress = Mathf.Clamp01(progress / Mathf.Clamp(timings.leanFirstFraction, 0.1f, 0.9f));
        bool evaluated = sampleFrame >= 0 && sampleFrame < Time.frameCount && stableLeanFrames >= 2;

        if (!leanDecided && HasSpineLean && leanProgress >= 1f && evaluated)
        {
            leanDecided = true;
            if (Vector3.Distance(sampledLeanShoulder, postureTarget) > EffectiveArmLength + spine.reachTolerance)
                extraLeanRequired = true;
        }

        if (extraLeanRequired)
            requestedLeanWeight = Mathf.MoveTowards(requestedLeanWeight, Mathf.Clamp01(spine.maxWeight),
                Time.deltaTime / Mathf.Max(0.1f, timings.leanFirstFraction));

        if (HasSpineLean) SetLeanWeight(Mathf.SmoothStep(0f, requestedLeanWeight, leanProgress));

        if (!crouchAuthorized && sampleFrame >= 0)
        {
            float leanCompletion = LeanSettled ? 1f : Mathf.Min(0.999f, Mathf.SmoothStep(0f, 1f, leanProgress));
            if (leanCompletion >= Mathf.Clamp01(timings.crouchStartLeanCompletion)) crouchAuthorized = true;
        }
        if (!crouchAuthorized) return;

        float desiredDepth = CalculateCrouchDepth(postureTarget);
        if (!crouchTargetValid)
        {
            crouchTargetDepth = desiredDepth;
            crouchTargetValid = true;
        }
        else if (Mathf.Abs(desiredDepth - crouchTargetDepth) > spine.reachTolerance)
        {
            float retargetSpeed = Mathf.Max(0.01f, crouch.maxDepth) / Mathf.Max(0.01f, timings.crouchDuration);
            crouchTargetDepth = Mathf.MoveTowards(crouchTargetDepth, desiredDepth, retargetSpeed * Time.deltaTime);
        }
        crouchTargetConverged = Mathf.Abs(desiredDepth - crouchTargetDepth) <= spine.reachTolerance;

        if (crouchTargetDepth > 0f)
            crouchProgress = Mathf.MoveTowards(crouchProgress, 1f, Time.deltaTime / Mathf.Max(0.01f, timings.crouchDuration));

        appliedCrouchDepth = crouchTargetDepth * Mathf.Clamp01(timings.crouchCurve.Evaluate(crouchProgress));
        if (appliedCrouchDepth > 0f && !feetPlanted) PlantFeet();

        SetCrouch(appliedCrouchDepth, 1f);
    }

    public IEnumerator ReachRoutine(Func<Pos> targetPoseProvider, GrabProfile profile, Action onContact = null, GrabIKTimings timings = null)
    {
        if (isGrabbing || !isActiveAndEnabled || targetPoseProvider == null || profile == null || armRig == null)
        {
            Debug.LogWarning("Cannot start reach. Missing dependencies.");
            yield break;
        }
        if (timings == null) timings = this.timings;

        // An action takes the arm from a running gesture: the new reachVersion makes the gesture stop on its next frame
        gestureActive = false;
        isGrabbing = true;
        int version = ++reachVersion;
        reachClampWarned = false;
        // Above 0 only after a takeover, blending on from it keeps the arm from dropping to its animated pose first
        float startWeight = armRig.weight;
        hand.GetPositionAndRotation(out Vector3 startPos, out Quaternion startRot);
        reachStartPosition = startPos;
        reachStartRotation = startRot;

        if (reachAnimator != null)
        {
            previousCullingMode = reachAnimator.cullingMode;
            reachAnimator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
        }

        try
        {
            handTarget.SetPositionAndRotation(startPos, startRot);

            Matrix4x4 offset = PoseUtil.Local(profile.handOffsetPosition, profile.handOffsetEuler);
            Matrix4x4 holdInHand = PoseUtil.Pose(hand).inverse * PoseUtil.Pose(holdPoint);

            Pos gripTarget = targetPoseProvider();
            Matrix4x4 desiredHoldPose = PoseUtil.Matrix(gripTarget) * offset;
            Vector3 desiredHoldPos = desiredHoldPose.GetPosition();

            Vector3 startDir = (startPos - upperArm.position).normalized;
            Vector3 targetDir = (desiredHoldPos - upperArm.position);
            targetDir = targetDir.sqrMagnitude > 0.001f ? targetDir.normalized : Vector3.forward;

            Quaternion armSwing = Quaternion.FromToRotation(startDir, targetDir);
            Quaternion targetRot = armSwing * startRot;

            Vector3 rightAxis = Vector3.Cross(Vector3.up, targetDir).normalized;
            if (rightAxis.sqrMagnitude > 0.001f) targetRot = Quaternion.AngleAxis(-20f, rightAxis) * targetRot;

            Vector3 localHoldPos = holdInHand.GetPosition();
            Vector3 targetPos = desiredHoldPos - (targetRot * localHoldPos);

            postureTarget = targetPos;
            requestedLeanWeight = CalculateLeanWeight(targetPos);
            PrepareSpineAim(targetPos);

            ResetPostureState();

            float duration = Mathf.Max(0.01f, timings.reachDuration);
            float elapsed = 0f;
            int finalPoseFrames = 0;
            float settleTime = Mathf.Clamp(timings.maxReachSettleTime, 0f, 0.5f);
            float crouchTime = Mathf.Max(0.01f, timings.crouchDuration);

            while (elapsed < duration + settleTime || (CrouchInProgress && elapsed < duration + settleTime + crouchTime))
            {
                if (version != reachVersion || !isGrabbing || !isActiveAndEnabled) yield break;
                elapsed += Time.deltaTime;

                // Keep evaluating tracking target in case it moves dynamically
                gripTarget = targetPoseProvider();
                desiredHoldPose = PoseUtil.Matrix(gripTarget) * offset;
                desiredHoldPos = desiredHoldPose.GetPosition();

                targetDir = (desiredHoldPos - upperArm.position);
                targetDir = targetDir.sqrMagnitude > 0.001f ? targetDir.normalized : Vector3.forward;
                armSwing = Quaternion.FromToRotation(startDir, targetDir);
                targetRot = armSwing * startRot;
                rightAxis = Vector3.Cross(Vector3.up, targetDir).normalized;
                if (rightAxis.sqrMagnitude > 0.001f) targetRot = Quaternion.AngleAxis(-20f, rightAxis) * targetRot;
                targetPos = desiredHoldPos - (targetRot * localHoldPos);

                float progress = Mathf.Clamp01(elapsed / duration);
                float t = progress >= 1f ? 1f : Mathf.Clamp01(timings.reachCurve.Evaluate(progress));
                handTarget.SetPositionAndRotation(ClampToReach(Vector3.Lerp(startPos, targetPos, t)), Quaternion.Slerp(startRot, targetRot, t));

                armRig.weight = Mathf.Lerp(startWeight, 1f, t);
                UpdateReachPosture(progress);
                UpdateTwist();

                if (progress >= 1f && sampleFrame >= 0 && !CrouchInProgress && Vector3.Distance(hand.position, targetPos) <= spine.reachTolerance)
                    finalPoseFrames++;
                else finalPoseFrames = 0;

                yield return null;
                LogArmDivergence(); // TEMP diagnostic for the arm flip, remove after
                if (finalPoseFrames >= 2) break;
            }

            resolvingPosture = false;
            if (version != reachVersion || !isGrabbing || !isActiveAndEnabled) yield break;
            handTarget.SetPositionAndRotation(ClampToReach(targetPos), targetRot);
            armRig.weight = 1f;
            yield return null;
            if (version != reachVersion || !isGrabbing || !isActiveAndEnabled) yield break;

            ContactError = Vector3.Distance(hand.position, targetPos);
            onContact?.Invoke();

            float blendDuration = Mathf.Max(0.01f, timings.ikBlendOutDuration);
            float blendElapsed = 0f;
            float initialCrouchDepth = appliedCrouchDepth;
            float targetLean = requestedLeanWeight;

            while (blendElapsed < blendDuration)
            {
                if (version != reachVersion || !isGrabbing || !isActiveAndEnabled) yield break;
                blendElapsed += Time.deltaTime;
                float t = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(blendElapsed / blendDuration));

                armRig.weight = 1f - t;
                appliedCrouchDepth = initialCrouchDepth * (1f - t);
                SetCrouch(appliedCrouchDepth, 1f);
                SetLeanWeight(Mathf.Lerp(targetLean, 0f, t));
                UpdateTwist();
                yield return null;
            }
        }
        finally
        {
            if (version == reachVersion) ResetReach();
        }
    }

    // TEMP diagnostic for the arm flip, remove after
    // Logs each frame the posed hand is far from the IK target, with everything that can move the arm
    private void LogArmDivergence()
    {
        float gap = Vector3.Distance(hand.position, handTarget.position);
        if (gap < 0.25f && armRig.weight < 0.5f) return; // also log the calm frames before the flip
        var sb = new System.Text.StringBuilder();
        sb.Append($"[ArmFlip] frame {Time.frameCount} t={Time.time:0.00} gap={gap:0.00} armW={armRig.weight:0.00} ");
        sb.Append($"target={handTarget.position} hand={hand.position} lean={leanWeight:0.00} crouch={appliedCrouchDepth:0.00} ");
        sb.Append($"crouchRigW={(crouch.rig != null ? crouch.rig.weight : -1f):0.00} twistW={twistWeight:0.00}");

        // Arm geometry after all rigs ran: a shoulder, b elbow, c hand, t target, h elbow hint
        Vector3 a = upperArm.position, b = forearm.position, c = hand.position, t = handTarget.position, h = elbowHint.position;
        Vector3 axis = (t - a).normalized;
        Vector3 elbowSide = Vector3.ProjectOnPlane(b - a, axis), hintSide = Vector3.ProjectOnPlane(h - a, axis);
        sb.Append($"\n  shoulder={a} elbow={b} hint={h} armLen={ArmLength:0.00} targetDist={Vector3.Distance(a, t):0.00}");
        // 0 when the hand lies on the shoulder-target line, which is what two-bone IK should produce
        sb.Append($" handOffLine={Vector3.Angle(c - a, t - a):0.0}deg");
        // Angle between elbow and hint around the shoulder-target line, near 180 means the hint is on the far side
        sb.Append($" elbowVsHint={Vector3.Angle(elbowSide, hintSide):0.0}deg elbowOff={elbowSide.magnitude:0.000} hintOff={hintSide.magnitude:0.000}");
        if (reachAnimator != null)
        {
            // Only the Arms layer matters here, the other layers were empty in the last log
            for (int i = 0; i < reachAnimator.layerCount; i++)
            {
                if (reachAnimator.GetLayerName(i) != "Arms") continue;
                sb.Append($"\n  layer {reachAnimator.GetLayerName(i)} w={reachAnimator.GetLayerWeight(i):0.00}:");
                foreach (var info in reachAnimator.GetCurrentAnimatorClipInfo(i)) sb.Append($" {info.clip.name}({info.weight:0.00})");
                foreach (var info in reachAnimator.GetNextAnimatorClipInfo(i)) sb.Append($" ->{info.clip.name}({info.weight:0.00})");
            }
        }
        Debug.Log(sb.ToString(), this);
    }

    private void ResetPostureState()
    {
        resolvingPosture = true;
        appliedCrouchDepth = 0f;
        crouchProgress = 0f;
        crouchTargetDepth = 0f;
        crouchTargetValid = false;
        crouchTargetConverged = false;
        leanDecided = false;
        crouchAuthorized = false;
        stableLeanFrames = 0;
        sampleFrame = -1;
    }

    private void OnDisable()
    {
        if (isGrabbing) ResetReach();
    }

    private void ResetReach()
    {
        if (reachAnimator != null && isGrabbing) reachAnimator.cullingMode = previousCullingMode;
        reachVersion++;
        SetCrouch(0f, 0f);
        feetPlanted = resolvingPosture = crouchAuthorized = extraLeanRequired = leanDecided = crouchTargetValid = crouchTargetConverged = false;
        sampleFrame = -1;
        stableLeanFrames = 0;
        appliedCrouchDepth = requestedLeanWeight = crouchProgress = crouchTargetDepth = 0f;
        spineAimDirection = Vector3.zero;

        ResetTwist();
        SetLeanWeight(0f);
        if (armRig != null) armRig.weight = 0f;
        if (handTarget != null && isGrabbing) handTarget.SetPositionAndRotation(reachStartPosition, reachStartRotation);
        isGrabbing = false;
    }

    /// <summary>Stops a running reach routine and restores the rig. Safe to call when idle.</summary>
    public void CancelReach()
    {
        if (isGrabbing) ResetReach();
    }

    /// <summary>
    /// Raises the hand to a pose, holds it and lowers it again, for gestures
    /// It only starts on a free arm, and an action that reaches meanwhile takes the arm over (see ReachRoutine)
    /// onRelease runs once, when the gesture lets go of the arm (lowering starts or an action took over)
    /// </summary>
    public IEnumerator GestureRoutine(Pos targetPose, float holdSeconds, Action<float> onReach = null, Action onRelease = null)
    {
        // A gesture only decorates speech, so it does not interrupt an action
        if (ArmInUse)
        {
            Debug.Log($"{name}: arm is in use, gesture skipped.", this);
            yield break;
        }

        gestureActive = true;
        int version = ++reachVersion;
        bool released = false;
        void Release()
        {
            if (released) return;
            released = true;
            onRelease?.Invoke();
        }

        try
        {
            Pos start = GetCurrentHandPose();
            float duration = Mathf.Max(0.01f, timings.reachDuration);
            for (float elapsed = 0f; elapsed < duration;)
            {
                elapsed += Time.deltaTime;
                float t = timings.reachCurve.Evaluate(Mathf.Clamp01(elapsed / duration));
                handTarget.SetPositionAndRotation(Vector3.Lerp(start.p, targetPose.p, t), Quaternion.Slerp(start.r, targetPose.r, t));
                armRig.weight = t;
                onReach?.Invoke(t);
                yield return null;
                // A newer reach owns the arm now, stop writing to it
                if (version != reachVersion) yield break;
            }
            armRig.weight = 1f;

            for (float held = 0f; held < holdSeconds; held += Time.deltaTime)
            {
                yield return null;
                if (version != reachVersion) yield break;
            }

            Release();
            float blendDuration = Mathf.Max(0.01f, timings.ikBlendOutDuration);
            for (float elapsed = 0f; elapsed < blendDuration;)
            {
                elapsed += Time.deltaTime;
                armRig.weight = 1f - Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(elapsed / blendDuration));
                yield return null;
                if (version != reachVersion) yield break;
            }
            armRig.weight = 0f;
        }
        finally
        {
            // After a takeover the new owner already cleared the flag and must keep the arm
            if (version == reachVersion) gestureActive = false;
            Release();
        }
    }

    private float LeanMaxOverReach => EffectiveArmLength * (1f - spine.startRatio) + spine.reachBonus;

    private float CalculateCrouchDepth(Vector3 targetPos)
    {
        if (crouch.rig == null || hips == null || sampleFrame < 0) return 0f;
        float reach = Mathf.Max(0.01f, EffectiveArmLength + crouch.reachMargin);
        float needed = ResidualCrouchDepth(sampledLeanShoulder, targetPos, reach);
        if (needed < Mathf.Max(0f, crouch.minDepth)) return 0f;
        return Mathf.Min(needed, Mathf.Max(0f, crouch.maxDepth));
    }

    public static float ResidualCrouchDepth(Vector3 leanShoulder, Vector3 targetPos, float reach)
    {
        Vector3 delta = targetPos - leanShoulder;
        double horizontalSquared = (double)delta.x * delta.x + (double)delta.z * delta.z;
        double reachSquared = (double)reach * reach;
        if (double.IsNaN(horizontalSquared) || double.IsInfinity(horizontalSquared) || float.IsNaN(delta.y) || float.IsInfinity(delta.y)
            || float.IsNaN(reach) || float.IsInfinity(reach) || reach <= 0f || delta.y >= 0f || horizontalSquared > reachSquared) return 0f;

        float allowedBelow = (float)Math.Sqrt(Math.Max(0d, reachSquared - horizontalSquared));
        return Mathf.Max(0f, -delta.y - allowedBelow);
    }

    private void PlantFeet()
    {
        if (crouch.leftFoot != null && crouch.leftFootTarget != null)
        {
            crouch.leftFoot.GetPositionAndRotation(out leftPlantPos, out leftPlantRot);
            crouch.leftFootTarget.SetPositionAndRotation(leftPlantPos, leftPlantRot);
        }
        if (crouch.rightFoot != null && crouch.rightFootTarget != null)
        {
            crouch.rightFoot.GetPositionAndRotation(out rightPlantPos, out rightPlantRot);
            crouch.rightFootTarget.SetPositionAndRotation(rightPlantPos, rightPlantRot);
        }
        feetPlanted = true;
    }

    private void SetCrouch(float depth, float amount)
    {
        if (crouch.rig == null) return;
        amount = Mathf.Clamp01(amount);
        crouch.rig.weight = depth > 0f ? 1f : 0f;

        if (crouch.hipsOverride == null || hips == null) return;
        Vector3 localDown = hips.InverseTransformDirection(Vector3.down);
        var data = crouch.hipsOverride.data;
        data.position = localDown * (depth * amount);
        crouch.hipsOverride.data = data;
    }

    private bool HasTwist => twist.chestConstraint != null && twist.chestTarget != null && twist.chestConstraint.data.constrainedObject != null;

    private void UpdateTwist()
    {
        if (!HasTwist) return;
        float lean = spine.maxWeight > 0.001f ? LeanWeight / spine.maxWeight : 0f;
        float crouchAmt = crouch.maxDepth > 0.001f ? appliedCrouchDepth / crouch.maxDepth : 0f;
        float demand = Mathf.Clamp01(Mathf.Max(lean, crouchAmt)) * twist.maxWeight;
        twistWeight = Mathf.MoveTowards(twistWeight, demand, timings.twistResponseSpeed * Time.deltaTime);
        twist.chestConstraint.weight = twistWeight;
    }

    private void ResetTwist()
    {
        twistWeight = 0f;
        if (twist.chestConstraint != null) twist.chestConstraint.weight = 0f;
    }

    public Quaternion GetHandRotationFacing(Vector3 targetForward, Vector3 targetUp)
    {
        Quaternion worldAim = Quaternion.LookRotation(targetForward.normalized, targetUp.normalized);
        Quaternion localHandBasis = Quaternion.LookRotation(handForward, handUp);
        return worldAim * Quaternion.Inverse(localHandBasis);
    }

    private float CalculateLeanWeight(Vector3 targetPos)
    {
        if (!HasSpineLean) return 0f;
        float comfortableReach = EffectiveArmLength * Mathf.Clamp01(spine.startRatio);
        float overReach = Vector3.Distance(upperArm.position, targetPos) - comfortableReach;
        return Mathf.Clamp01(overReach / Mathf.Max(0.01f, LeanMaxOverReach)) * Mathf.Clamp01(spine.maxWeight);
    }

    private SpineLeanLink BaseLink
    {
        get
        {
            if (spine.chain == null) return null;
            for (int i = 0; i < spine.chain.Length; i++)
                if (spine.chain[i] != null && spine.chain[i].IsValid) return spine.chain[i];
            return null;
        }
    }

    private SpineLeanLink TopLink
    {
        get
        {
            if (spine.chain == null) return null;
            for (int i = spine.chain.Length - 1; i >= 0; i--)
                if (spine.chain[i] != null && spine.chain[i].IsValid) return spine.chain[i];
            return null;
        }
    }

    private bool HasSpineLean => BaseLink != null;

    private void SetLeanWeight(float weight)
    {
        leanWeight = Mathf.Clamp01(weight);
        if (spine.chain == null) return;
        foreach (var link in spine.chain)
            if (link != null && link.constraint != null)
                link.constraint.weight = leanWeight * link.weightScale;
    }

    private void PrepareSpineAim(Vector3 targetPos)
    {
        var reference = TopLink;
        if (reference == null) return;

        foreach (var link in spine.chain)
        {
            if (link == null || !link.IsValid) continue;
            link.axis = ((IMultiAimConstraintData)link.constraint.data).aimAxis;
            link.neutralAim = link.Bone.TransformDirection(link.axis).normalized;
        }

        Transform refBone = reference.Bone;
        Vector3 neutral = reference.neutralAim;
        Vector3 forward = Vector3.ProjectOnPlane(neutral, Vector3.up).normalized;
        if (forward.sqrMagnitude < 0.001f) forward = crouch.hintAnchor.forward;

        Vector3 direction = targetPos - refBone.position;
        if (direction.sqrMagnitude < 0.001f) direction = neutral;

        float ahead = Mathf.Max(0.01f, Vector3.Dot(direction, forward));
        float pitch = Mathf.Atan2(-direction.y, ahead) * Mathf.Rad2Deg;
        if (targetPos.y < upperArm.position.y) pitch += spine.extraDownwardPitch;
        pitch = Mathf.Clamp(pitch, 0f, spine.maxForwardAngle);

        Vector3 desired = forward * Mathf.Cos(pitch * Mathf.Deg2Rad) + Vector3.down * Mathf.Sin(pitch * Mathf.Deg2Rad);
        spineAimDirection = Vector3.RotateTowards(neutral, desired, Mathf.Clamp(spine.maxForwardAngle, 0f, 85f) * Mathf.Deg2Rad, 0f).normalized;
        UpdateSpineAim();
    }

    private void UpdateSpineAim()
    {
        if (spine.chain != null && spineAimDirection.sqrMagnitude > 0.001f)
        {
            foreach (var link in spine.chain)
                if (link != null && link.IsValid)
                    link.aimTarget.position = link.Bone.position + spineAimDirection;
        }
        if (HasTwist && isGrabbing) twist.chestTarget.position = postureTarget;
    }

    private void OnDrawGizmosSelected()
    {
        if (!gizmos || upperArm == null || forearm == null || hand == null) return;
        float currentArmLength = Application.isPlaying && armLength > 0f ? armLength :
            (Vector3.Distance(upperArm.position, forearm.position) + Vector3.Distance(forearm.position, hand.position) + spine.armLengthOffset);
        float effectiveLength = Mathf.Max(0.01f, currentArmLength - spine.overshoot);

        Gizmos.color = Color.cyan; Gizmos.DrawWireSphere(upperArm.position, effectiveLength * spine.startRatio);
        Gizmos.color = Color.red; Gizmos.DrawWireSphere(upperArm.position, effectiveLength);

        if (handTarget != null)
        {
            Gizmos.color = Color.yellow; Gizmos.DrawLine(upperArm.position, handTarget.position);
            Gizmos.DrawWireSphere(handTarget.position, 0.025f);
        }

        if (spine.chain != null && HasSpineLean)
        {
            Gizmos.color = Color.green;
            foreach (var link in spine.chain)
            {
                if (link == null || !link.IsValid) continue;
                Gizmos.DrawLine(link.Bone.position, link.aimTarget.position); Gizmos.DrawWireSphere(link.aimTarget.position, 0.025f);
            }
        }

        if (Application.isPlaying && isGrabbing)
        {
            Gizmos.color = Color.magenta; Gizmos.DrawLine(sampledLeanShoulder, sampledShoulder);
        }
    }
}