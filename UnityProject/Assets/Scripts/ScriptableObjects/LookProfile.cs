using UnityEngine;

[CreateAssetMenu(menuName = "NPC/Look Profile", fileName = "LookProfile")]
public class LookProfile : ScriptableObject
{
    [Header("Sight")]
    [field: SerializeField] public float MaxSightDistance { get; private set; } = 6f;
    [field: SerializeField] public float CheckInterval { get; private set; } = 0.1f;
    [Tooltip("The target position is probably an item's pivot or center, or a point on a surface. Without tolerance, the ray would hit the item's own collider (or the table it sits on) slightly before reaching that point and report \"blocked\".")]
    [field: SerializeField] public float ItemTolerance { get; private set; } = 0.5f;
    [Tooltip("How much time extra before flagging that the npc can't see the target")]
    [field: SerializeField] public float SightGrace { get; private set; }

    [Header("Blending")]
    [Tooltip("How fast does the head look to a certain position")]
    [field: SerializeField] public float TurnDuration { get; private set; } = 0.2f;
    [field: SerializeField] public AnimationCurve LookCurve { get; private set; } = AnimationCurve.Linear(0f, 0f, 1f, 1f);

    [Header("Head vs Body")]
    [Tooltip("If the target is within this many degrees of where the NPC is already facing, " +
             "the NPC only looks at it with its head instead of turning its body.")]
    [field: SerializeField, Range(0f, 90f)] public float LookOnlyAngle { get; private set; } = 30f;

    [Header("Linger")]
    [Tooltip("How long does it still look at the item after arriving at it")]
    [field: SerializeField] public float WalkLinger { get; private set; } = 0.9f;
    [Tooltip("How long does it still look at the item after grabbing it")]
    [field: SerializeField] public float GrabLinger { get; private set; } = 0.5f;

    [Header("Head Smoothing")]
    [field: SerializeField] public float TargetSmoothTime { get; private set; } = 0.2f;
    [Tooltip("Maximum head turn speed in degrees/sec (0 = unlimited).")]
    [field: SerializeField] public float MaxTurnSpeed { get; private set; } = 240f;
    [Tooltip("Fixed distance to keep the floater from the head (avoids Spine/Neck/Head parallax flips).")]
    [field: SerializeField] public float FloaterDistance { get; private set; } = 3f;

    [Header("Limits")]
    [Tooltip("Automatically reads yaw/pitch limits from single-axis MultiAimConstraints using their Aim/Up axes.")]
    [field: SerializeField] public bool ReadLimitsFromConstraints { get; private set; } = true;
    [field: SerializeField] public Vector2 YawLimits { get; private set; } = new Vector2(-75f, 75f);
    [field: SerializeField] public Vector2 PitchLimits { get; private set; } = new Vector2(-25f, 25f);

    [Header("Debug")]
    [field: SerializeField] public bool DebugDraw { get; private set; } = true;

}