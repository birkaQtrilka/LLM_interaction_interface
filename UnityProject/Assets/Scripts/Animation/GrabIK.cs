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

    [Header("A/B Control")]
    [Tooltip("Reaches go to a fixed point in front of the NPC instead of the real target, with no lean, crouch or twist, like a canned animation.")]
    [SerializeField] private bool _controlMode;
    [Tooltip("Where the hold point goes in control mode, relative to the shoulder in body space (x right, y up, z forward).")]
    [SerializeField] private Vector3 _controlReachOffset = new Vector3(0f, -0.1f, 0.45f);

    public bool ControlMode { get => _controlMode; set => _controlMode = value; }
    private bool controlReach; // latched at reach start so a mid-reach toggle can't half-apply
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
    public float EffectiveArmLength => Mathf.Max(0.01f, ArmLength);
    public float MaxReachDistance => EffectiveArmLength + (HasSpineLean ? Mathf.Max(0f, spine.reachBonus) : 0f);
    public float MaxCrouchDepth => (crouch.rig != null && (hips != null || (crouch.hipsOverride != null && crouch.hipsOverride.data.constrainedObject != null)))
        ? Mathf.Max(0f, crouch.maxDepth) : 0f;
    // ---- Debug / tuning access (GrabIKDebugger + GrabIKTuner) ----
    public GrabIKSpineSettings SpineSettings => spine;
    public GrabIKCrouchSettings CrouchSettings => crouch;
    public GrabIKTwistSettings TwistSettings => twist;
    public GrabIKTimings Timings => timings;
    public Transform Hips => hips != null ? hips
        : (crouch.hipsOverride != null ? crouch.hipsOverride.data.constrainedObject : null);
    public Vector3 PostureTarget => postureTarget;
    public Vector3 SampledLeanShoulder => sampledLeanShoulder;
    public float CrouchTargetDepth => crouchTargetDepth;
    public float TwistWeight => twistWeight;
    public float ArmWeight => armRig != null ? armRig.weight : 0f;
    public bool ExtraLeanRequired => extraLeanRequired;
    public bool HasLean => HasSpineLean;
    public bool HasTwistConstraint => HasTwist;
    public float MaxArmStretch => maxArmStretch;
    public float ChainLength => chainLength > 0f ? chainLength
        : (upperArm != null && forearm != null && hand != null
            ? Vector3.Distance(upperArm.position, forearm.position) + Vector3.Distance(forearm.position, hand.position) : 0f);
    /// <summary>Seconds since the current reach started (keeps counting through the blend-out)</summary>
    public float ReachTime { get; private set; }
    public float PreviewLeanWeight(Vector3 targetPos) => CalculateLeanWeight(targetPos);
    private Vector3[] sampledBonePositions, sampledBoneAims;
    private Vector3[] scratchBonePositions, scratchBoneAims;
    private Vector3 sampledTwistPos, sampledTwistAim;
    private Quaternion sampledTwistRot;

    /// <summary>Spine aim for a target without touching any state (edit-mode preview)</summary>
    public Vector3 PreviewSpineAim(Vector3 targetPos, out Vector3 neutral)
    {
        neutral = Vector3.forward;
        var top = TopLink;
        if (top == null) return neutral;
        neutral = top.Bone.TransformDirection(((IMultiAimConstraintData)top.constraint.data).aimAxis).normalized;
        return ComputeSpineAim(targetPos, neutral);
    }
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
    private bool isGrabbing, gestureActive, crouchAuthorized, feetPlanted, hintsCaptured;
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
    public Pos CalculatePointPose(Vector3 targetPosition, float distanceOffset = 0f)
    {
        Vector3 shoulderPos = upperArm.position;
        Vector3 toTarget = targetPosition - shoulderPos;
        Vector3 targetDir = toTarget.sqrMagnitude > 0.0001f ? toTarget.normalized : transform.forward;
        Quaternion targetRot = GetHandRotationFacing(targetDir, Vector3.up);

        // Real bone length, not the current (bent) hand distance
        float reach = Mathf.Max(0.01f, ChainLength * maxArmStretch - distanceOffset);
        return new Pos(shoulderPos + targetDir * reach, targetRot);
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
        if (controlReach) { sampleFrame = Time.frameCount; return; }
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

        if (spine.chain != null)
        {
            int len = spine.chain.Length;
            if (sampledBonePositions == null || sampledBonePositions.Length != len)
            {
                sampledBonePositions = new Vector3[len];
                sampledBoneAims = new Vector3[len];
                scratchBonePositions = new Vector3[len];
                scratchBoneAims = new Vector3[len];
            }

            for (int i = 0; i < len; i++)
            {
                var link = spine.chain[i];
                if (link == null || !link.IsValid) continue;
                // Subtract crouchOffset so bone pivots live in the same un-crouched space as sampledLeanShoulder
                sampledBonePositions[i] = link.Bone.position - crouchOffset;
                sampledBoneAims[i] = link.Bone.TransformDirection(link.axis).normalized;
            }
        }
        if (HasTwist && (object)twist.chestConstraint is MultiAimConstraint twistAim)
        {
            Transform chest = twistAim.data.constrainedObject;
            sampledTwistPos = chest.position - crouchOffset;
            sampledTwistRot = chest.rotation;
            sampledTwistAim = chest.TransformDirection(((IMultiAimConstraintData)twistAim.data).aimAxis).normalized;
        }
        sampleFrame = Time.frameCount;
        UpdateSpineAim();
    }

    private Vector3 PredictPostLeanShoulder(float targetLeanWeight)
    {
        Vector3 predicted = sampledLeanShoulder;
        if (spineAimDirection.sqrMagnitude < 0.001f) return predicted;

        bool hasTwistAim = HasTwist && (object)twist.chestConstraint is MultiAimConstraint;
        MultiAimConstraint twistAim = hasTwistAim ? (MultiAimConstraint)(object)twist.chestConstraint : null;
        Transform chestBone = twistAim != null ? twistAim.data.constrainedObject : null;

        Vector3 twistPos = sampledTwistPos;
        Quaternion twistRot = sampledTwistRot;
        Vector3 twistAimDir = sampledTwistAim;

        if (HasSpineLean && spine.chain != null && sampledBonePositions != null)
        {
            int len = spine.chain.Length;
            Array.Copy(sampledBonePositions, scratchBonePositions, len);
            Array.Copy(sampledBoneAims, scratchBoneAims, len);

            for (int i = 0; i < len; i++)
            {
                var link = spine.chain[i];
                if (link == null || !link.IsValid) continue;

                float currentW = Mathf.Clamp01(sampledLeanWeight * link.weightScale);
                float targetW = Mathf.Clamp01(targetLeanWeight * link.weightScale);
                if (targetW <= currentW + 0.0001f) continue;

                float frac = Mathf.Clamp01((targetW - currentW) / Mathf.Max(0.001f, 1f - currentW));
                Quaternion fullRot = Quaternion.FromToRotation(scratchBoneAims[i], spineAimDirection);
                Quaternion deltaRot = Quaternion.Slerp(Quaternion.identity, fullRot, frac);

                Vector3 pivot = scratchBonePositions[i];
                predicted = pivot + deltaRot * (predicted - pivot);

                if (chestBone != null && (chestBone == link.Bone || chestBone.IsChildOf(link.Bone)))
                {
                    twistPos = pivot + deltaRot * (twistPos - pivot);
                    twistRot = deltaRot * twistRot;
                    twistAimDir = deltaRot * twistAimDir;
                }

                for (int j = i + 1; j < len; j++)
                {
                    if (spine.chain[j] == null || !spine.chain[j].IsValid) continue;
                    scratchBonePositions[j] = pivot + deltaRot * (scratchBonePositions[j] - pivot);
                    scratchBoneAims[j] = deltaRot * scratchBoneAims[j];
                }
            }
        }

        if (twistAim != null && !twistAim.data.maintainOffset)
        {
            float targetLeanNorm = spine.maxWeight > 0.001f ? targetLeanWeight / spine.maxWeight : 0f;
            float currentTwistW = Mathf.Clamp01(twistWeight);
            float targetTwistW = Mathf.Clamp01(targetLeanNorm * twist.maxWeight);

            if (targetTwistW > currentTwistW + 0.0001f)
            {
                Vector3 toTarget = postureTarget - twistPos;
                if (toTarget.sqrMagnitude > 0.0001f)
                {
                    float frac = Mathf.Clamp01((targetTwistW - currentTwistW) / Mathf.Max(0.001f, 1f - currentTwistW));
                    Quaternion fullRot = Quaternion.FromToRotation(twistAimDir, toTarget.normalized);

                    var data = twistAim.data;
                    if (!data.constrainedXAxis || !data.constrainedYAxis || !data.constrainedZAxis)
                    {
                        Quaternion localDelta = Quaternion.Inverse(twistRot) * fullRot * twistRot;
                        Vector3 e = localDelta.eulerAngles;
                        if (!data.constrainedXAxis) e.x = 0f;
                        if (!data.constrainedYAxis) e.y = 0f;
                        if (!data.constrainedZAxis) e.z = 0f;
                        fullRot = twistRot * Quaternion.Euler(e) * Quaternion.Inverse(twistRot);
                    }

                    Quaternion deltaRot = Quaternion.Slerp(Quaternion.identity, fullRot, frac);
                    predicted = twistPos + deltaRot * (predicted - twistPos);
                }
            }
        }

        return predicted;
    }

    private bool LeanSettled => controlReach || !HasSpineLean || (leanDecided && stableLeanFrames >= 2);
    private bool CrouchInProgress => crouchAuthorized && crouchTargetDepth > 0f
    && (crouchProgress < 1f || !crouchTargetConverged);

    private float CalculateCrouchDepthFrom(Vector3 leanShoulder, Vector3 targetPos)
    {
        if (crouch.rig == null || hips == null || sampleFrame < 0) return 0f;
        float needed = ResidualCrouchDepth(leanShoulder, targetPos, EffectiveArmLength);
        if (needed < Mathf.Max(0f, crouch.minDepth)) return 0f;
        return Mathf.Min(needed, Mathf.Max(0f, crouch.maxDepth));
    }

    private void UpdateReachPosture(float progress)
    {
        float leanProgress = Mathf.Clamp01(progress / Mathf.Clamp(timings.leanFirstFraction, 0.1f, 0.9f));
        bool hasSample = sampleFrame >= 0;

        Vector3 predictedShoulder = hasSample ? PredictPostLeanShoulder(requestedLeanWeight) : upperArm.position;

        if (HasSpineLean && hasSample)
        {
            if (!leanDecided)
            {
                leanDecided = true;
                if (Vector3.Distance(predictedShoulder, postureTarget) > EffectiveArmLength + spine.reachTolerance)
                {
                    extraLeanRequired = true;
                    // Promote target lean weight immediately; SetLeanWeight still eases it in via leanProgress
                    requestedLeanWeight = Mathf.Clamp01(spine.maxWeight);
                    predictedShoulder = PredictPostLeanShoulder(requestedLeanWeight);
                }
            }
            else if (leanProgress >= 1f && stableLeanFrames >= 2
                     && Vector3.Distance(sampledLeanShoulder, postureTarget) > EffectiveArmLength + spine.reachTolerance)
            {
                // Fallback if twist/animation shifted the real shoulder slightly short of prediction
                extraLeanRequired = true;
                requestedLeanWeight = Mathf.MoveTowards(requestedLeanWeight, Mathf.Clamp01(spine.maxWeight),
                    Time.deltaTime / Mathf.Max(0.1f, timings.leanFirstFraction));
                predictedShoulder = PredictPostLeanShoulder(requestedLeanWeight);
            }

            SetLeanWeight(Mathf.SmoothStep(0f, requestedLeanWeight, leanProgress));
        }

        if (!crouchAuthorized && hasSample)
        {
            // crouchStartLeanCompletion now acts as a true overlap control (0 = immediate, 0.25 = lean leads slightly)
            float leanCompletion = Mathf.SmoothStep(0f, 1f, leanProgress);
            if (leanCompletion >= Mathf.Clamp01(timings.crouchStartLeanCompletion))
                crouchAuthorized = true;
        }
        if (!crouchAuthorized) return;

        float desiredDepth = CalculateCrouchDepthFrom(predictedShoulder, postureTarget);
        if (!crouchTargetValid)
        {
            crouchTargetDepth = desiredDepth;
            crouchTargetValid = true;
            if (desiredDepth <= 0f || Mathf.Abs(desiredDepth - crouchTargetDepth) > spine.reachTolerance)
            {
                float retargetSpeed = Mathf.Max(0.01f, crouch.maxDepth) / Mathf.Max(0.01f, timings.crouchDuration);
                crouchTargetDepth = Mathf.MoveTowards(crouchTargetDepth, desiredDepth, retargetSpeed * Time.deltaTime);
            }
        }
        else if (desiredDepth <= 0f || Mathf.Abs(desiredDepth - crouchTargetDepth) > spine.reachTolerance)
        {
            float retargetSpeed = Mathf.Max(0.01f, crouch.maxDepth) / Mathf.Max(0.01f, timings.crouchDuration);
            crouchTargetDepth = Mathf.MoveTowards(crouchTargetDepth, desiredDepth, retargetSpeed * Time.deltaTime);
        }

        crouchTargetConverged = desiredDepth <= 0f
            ? crouchTargetDepth <= 0.0001f
            : Mathf.Abs(desiredDepth - crouchTargetDepth) <= spine.reachTolerance;

        if (crouchTargetDepth > 0f)
            crouchProgress = Mathf.MoveTowards(crouchProgress, 1f, Time.deltaTime / Mathf.Max(0.01f, timings.crouchDuration));
        else
            crouchProgress = 0f;

        appliedCrouchDepth = crouchTargetDepth * Mathf.Clamp01(timings.crouchCurve.Evaluate(crouchProgress));
        if (appliedCrouchDepth > 0f && !feetPlanted) PlantFeet();

        SetCrouch(appliedCrouchDepth, 1f);
    }

    public IEnumerator ReachRoutine(Func<Pos> targetPoseProvider, GrabProfile profile, Action onContact = null, GrabIKTimings timings = null, Transform aimObject = null)
    {
        if (isGrabbing || !isActiveAndEnabled || targetPoseProvider == null || profile == null || armRig == null)
        {
            Debug.LogWarning("Cannot start reach. Missing dependencies.");
            yield break;
        }
        if (timings == null) timings = this.timings;
        controlReach = _controlMode;
        Transform ctrlAnchor = crouch.hintAnchor != null ? crouch.hintAnchor : transform.root;
        Vector3 ctrlLocal = controlReach
            ? ctrlAnchor.InverseTransformPoint(upperArm.position) + _controlReachOffset
            : Vector3.zero;
        bool control = controlReach;

        // In control mode the point is fixed in the body frame, so it follows the NPC while walking
        Pos GetTargetPose() => control
            ? new Pos(ctrlAnchor.TransformPoint(ctrlLocal), ctrlAnchor.rotation)
            : targetPoseProvider();

        // An action takes the arm from a running gesture: the new reachVersion makes the gesture stop on its next frame
        gestureActive = false;
        isGrabbing = true;
        int version = ++reachVersion;
        ReachTime = 0f;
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

            Matrix4x4 offset = control ? Matrix4x4.identity : PoseUtil.Local(profile.handOffsetPosition, profile.handOffsetEuler);
            Matrix4x4 holdInHand = PoseUtil.Pose(hand).inverse * PoseUtil.Pose(holdPoint);

            Pos gripTarget = GetTargetPose();
            Matrix4x4 desiredHoldPose = PoseUtil.Matrix(gripTarget) * offset;
            Vector3 desiredHoldPos = desiredHoldPose.GetPosition();

            Vector3 startDir = (startPos - upperArm.position).normalized;
            Vector3 fallbackForward = transform.root.forward.sqrMagnitude > 0.001f ? transform.root.forward : Vector3.forward;

            // If aiming a held item (e.g. a syringe), read its forward axis in hand-local space so
            // bone-axis conventions (e.g. MetaHuman hand_r along X), holdPoint, GripSpot, and any
            // profile offset are all accounted for automatically.
            bool hasAimObject = !control && aimObject != null && aimObject.IsChildOf(hand);
            Vector3 aimLocalAxis = Vector3.zero;
            if (hasAimObject)
            {
                Vector3 localFwd = hand.InverseTransformDirection(aimObject.forward);
                if (localFwd.sqrMagnitude > 0.0001f) aimLocalAxis = localFwd.normalized;
                else hasAimObject = false;
            }

            Quaternion ComputeTargetRotation(Vector3 reachDir)
            {
                if (hasAimObject)
                {
                    if (aimObject != null && aimObject.IsChildOf(hand))
                    {
                        Vector3 currentLocalFwd = hand.InverseTransformDirection(aimObject.forward);
                        if (currentLocalFwd.sqrMagnitude > 0.0001f) aimLocalAxis = currentLocalFwd.normalized;
                    }
                    return GetHandRotationAligningAxis(aimLocalAxis, handUp, reachDir, Vector3.up);
                }

                Quaternion armSwing = Quaternion.FromToRotation(startDir, reachDir);
                Quaternion rot = armSwing * startRot;
                Vector3 rightAxis = Vector3.Cross(Vector3.up, reachDir).normalized;
                if (rightAxis.sqrMagnitude > 0.001f) rot = Quaternion.AngleAxis(-20f, rightAxis) * rot;
                return rot;
            }

            Vector3 targetDir = desiredHoldPos - upperArm.position;
            targetDir = targetDir.sqrMagnitude > 0.001f ? targetDir.normalized : fallbackForward;

            Quaternion targetRot = ComputeTargetRotation(targetDir);

            Vector3 localHoldPos = holdInHand.GetPosition();
            Vector3 targetPos = desiredHoldPos - (targetRot * localHoldPos);

            postureTarget = targetPos;
            requestedLeanWeight = control ? 0f : CalculateLeanWeight(targetPos);
            if (!control) PrepareSpineAim(targetPos);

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
                ReachTime = elapsed;
                // Keep evaluating tracking target in case it moves dynamically
                gripTarget = GetTargetPose();
                desiredHoldPose = PoseUtil.Matrix(gripTarget) * offset;
                desiredHoldPos = desiredHoldPose.GetPosition();

                targetDir = desiredHoldPos - upperArm.position;
                targetDir = targetDir.sqrMagnitude > 0.001f ? targetDir.normalized : fallbackForward;
                targetRot = ComputeTargetRotation(targetDir);
                targetPos = desiredHoldPos - (targetRot * localHoldPos);

                float progress = Mathf.Clamp01(elapsed / duration);
                float t = progress >= 1f ? 1f : Mathf.Clamp01(timings.reachCurve.Evaluate(progress));
                handTarget.SetPositionAndRotation(ClampToReach(Vector3.Lerp(startPos, targetPos, t)), Quaternion.Slerp(startRot, targetRot, t));

                armRig.weight = Mathf.Lerp(startWeight, 1f, t);
                // inside the loop
                if (!control)
                {
                    UpdateReachPosture(progress);
                    UpdateTwist();
                }

                if (progress >= 1f && sampleFrame >= 0 && LeanSettled && !CrouchInProgress
                    && Vector3.Distance(hand.position, targetPos) <= spine.reachTolerance)
                    finalPoseFrames++;
                else finalPoseFrames = 0;

                yield return null;
                if (finalPoseFrames >= 2) break;
            }

            if (version != reachVersion || !isGrabbing || !isActiveAndEnabled) yield break;
            handTarget.SetPositionAndRotation(ClampToReach(targetPos), targetRot);
            armRig.weight = 1f;
            yield return null;
            if (version != reachVersion || !isGrabbing || !isActiveAndEnabled) yield break;
            float contactTime = elapsed;
            ContactError = Vector3.Distance(hand.position, targetPos);
            onContact?.Invoke();

            float blendDuration = Mathf.Max(0.01f, timings.ikBlendOutDuration);
            float blendElapsed = 0f;
            float initialCrouchDepth = appliedCrouchDepth;
            float targetLean = requestedLeanWeight;
            Transform anchor = crouch.hintAnchor != null ? crouch.hintAnchor : transform.root;
            Vector3 blendLocalPos = anchor.InverseTransformPoint(handTarget.position);
            Quaternion blendLocalRot = Quaternion.Inverse(anchor.rotation) * handTarget.rotation;
            while (blendElapsed < blendDuration)
            {
                if (version != reachVersion || !isGrabbing || !isActiveAndEnabled) yield break;
                blendElapsed += Time.deltaTime;
                ReachTime = contactTime + blendElapsed;
                float t = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(blendElapsed / blendDuration));

                armRig.weight = 1f - t;
                appliedCrouchDepth = initialCrouchDepth * (1f - t);
                SetCrouch(appliedCrouchDepth, 1f);
                SetLeanWeight(Mathf.Lerp(targetLean, 0f, t));
                UpdateTwist();
                Vector3 desiredWorld = anchor.TransformPoint(blendLocalPos);
                Vector3 fromShoulder = desiredWorld - upperArm.position;
                float maxDist = chainLength * maxArmStretch;
                Vector3 clampedPos = fromShoulder.magnitude > maxDist
                    ? upperArm.position + fromShoulder.normalized * maxDist
                    : desiredWorld;
                handTarget.SetPositionAndRotation(clampedPos, anchor.rotation * blendLocalRot);
                yield return null;
            }
        }
        finally
        {
            if (version == reachVersion) ResetReach();
        }
    }

    private void ResetPostureState()
    {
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
        feetPlanted = crouchAuthorized = extraLeanRequired = leanDecided = crouchTargetValid = crouchTargetConverged = false;
        sampleFrame = -1;
        stableLeanFrames = 0;
        appliedCrouchDepth = requestedLeanWeight = crouchProgress = crouchTargetDepth = 0f;
        spineAimDirection = Vector3.zero;
        ReachTime = 0f;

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
    public IEnumerator GestureRoutine(Pos targetPose, float holdSeconds, Action<float> onReach = null, Action onRelease = null, GrabIKTimings timing = null)
    {
        timing ??= timings;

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
            float duration = Mathf.Max(0.01f, timing.reachDuration);

            Pos start = GetCurrentHandPose();
            Vector3 startOffset = start.p - upperArm.position;
            float startLen = startOffset.magnitude;
            Vector3 startDir = startOffset / Mathf.Max(0.0001f, startLen);

            for (float elapsed = 0f; elapsed < duration;)
            {
                elapsed += Time.deltaTime;
                float t = timing.reachCurve.Evaluate(Mathf.Clamp01(elapsed / duration));

                Vector3 shoulder = upperArm.position;
                Vector3 toTarget = targetPose.p - shoulder;
                float targetLen = toTarget.magnitude;
                Vector3 targetDir = toTarget / Mathf.Max(0.0001f, targetLen);

                Vector3 dir = Vector3.Slerp(startDir, targetDir, t);
                float len = Mathf.Lerp(startLen, targetLen, t);
                handTarget.SetPositionAndRotation(
                    ClampToReach(shoulder + dir * len),
                    Quaternion.Slerp(start.r, targetPose.r, t));

                armRig.weight = t;
                onReach?.Invoke(t);
                yield return null;
                if (version != reachVersion) yield break;
            }
            armRig.weight = 1f;

            for (float held = 0f; held < holdSeconds; held += Time.deltaTime)
            {
                handTarget.position = ClampToReach(targetPose.p);
                yield return null;
                if (version != reachVersion) yield break;
            }

            Release();
            float blendDuration = Mathf.Max(0.01f, timing.ikBlendOutDuration);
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
        float reach = EffectiveArmLength;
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
        return GetHandRotationAligningAxis(handForward, handUp, targetForward, targetUp);
    }

    /// <summary>
    /// Computes the world rotation for <see cref="hand"/> that points <paramref name="localAimAxis"/>
    /// (expressed in <see cref="hand"/> local space) along <paramref name="targetForward"/>, while
    /// keeping <paramref name="localUpAxis"/> aligned as closely as possible with <paramref name="targetUp"/>.
    /// </summary>
    public Quaternion GetHandRotationAligningAxis(Vector3 localAimAxis, Vector3 localUpAxis, Vector3 targetForward, Vector3 targetUp)
    {
        Vector3 fwd = targetForward.sqrMagnitude > 0.0001f ? targetForward.normalized : Vector3.forward;
        Vector3 up = targetUp.sqrMagnitude > 0.0001f ? targetUp.normalized : Vector3.up;
        if (Mathf.Abs(Vector3.Dot(fwd, up)) > 0.99f)
            up = Mathf.Abs(Vector3.Dot(fwd, Vector3.forward)) < 0.99f ? Vector3.forward : Vector3.right;

        Vector3 fallbackLocalFwd = handForward.sqrMagnitude > 0.0001f ? handForward.normalized : Vector3.right;
        Vector3 localFwd = localAimAxis.sqrMagnitude > 0.0001f ? localAimAxis.normalized : fallbackLocalFwd;
        Vector3 fallbackLocalUp = handUp.sqrMagnitude > 0.0001f ? handUp.normalized : Vector3.up;
        Vector3 localUp = localUpAxis.sqrMagnitude > 0.0001f ? localUpAxis.normalized : fallbackLocalUp;
        if (Mathf.Abs(Vector3.Dot(localFwd, localUp)) > 0.99f)
            localUp = Mathf.Abs(Vector3.Dot(localFwd, Vector3.up)) < 0.99f ? Vector3.up : Vector3.right;

        Quaternion worldAim = Quaternion.LookRotation(fwd, up);
        Quaternion localBasis = Quaternion.LookRotation(localFwd, localUp);
        return worldAim * Quaternion.Inverse(localBasis);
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

    private Vector3 ComputeSpineAim(Vector3 targetPos, Vector3 neutral)
    {
        Transform refBone = TopLink.Bone;
        Vector3 forward = Vector3.ProjectOnPlane(neutral, Vector3.up).normalized;
        if (forward.sqrMagnitude < 0.001f)
            forward = (crouch.hintAnchor != null ? crouch.hintAnchor : transform.root).forward;

        Vector3 direction = targetPos - refBone.position;
        if (direction.sqrMagnitude < 0.001f) direction = neutral;

        float ahead = Mathf.Max(0.01f, Vector3.Dot(direction, forward));
        float pitch = Mathf.Atan2(-direction.y, ahead) * Mathf.Rad2Deg;
        if (targetPos.y < upperArm.position.y) pitch += spine.extraDownwardPitch;
        pitch = Mathf.Clamp(pitch, 0f, spine.maxForwardAngle);

        Vector3 desired = forward * Mathf.Cos(pitch * Mathf.Deg2Rad) + Vector3.down * Mathf.Sin(pitch * Mathf.Deg2Rad);
        return Vector3.RotateTowards(neutral, desired, Mathf.Clamp(spine.maxForwardAngle, 0f, 85f) * Mathf.Deg2Rad, 0f).normalized;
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

        spineAimDirection = ComputeSpineAim(targetPos, reference.neutralAim);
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
        float effectiveLength = EffectiveArmLength;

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