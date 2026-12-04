using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Turns an NPC into the A/B "control": walking + default grab/use/door behaviour, no procedural animation.
/// Put on the NPC root of the control prefab. Runs before everything else so the
/// RigBuilder never builds its graph.
/// </summary>
[DefaultExecutionOrder(-1000)]
[DisallowMultipleComponent]
public class ControlNPCSetup : MonoBehaviour
{
    [Tooltip("Component type names (searched on this object and all children) that get disabled.")]
    [SerializeField]
    private string[] disableComponentTypes =
    {
        "RigBuilder",            // all Animation Rigging constraints (arm IK, lean, crouch, twist, head)
        "GrabIK",
        "LookAtIK",
        "EmotionalTickPlayer",
    };
    [Tooltip("Freeze the emotion at its initial state so Arousal/Valence stay constant (walk blend trees stay on the same clips).")]
    [SerializeField] private bool lockEmotion = true;
    [SerializeField] private bool logResult = true;

    private void Awake()
    {
        var hand = GetComponent<HandController>();
        if (hand != null) hand.ControlMode = true;

        var use = GetComponent<NPCUseController>();
        if (use != null) use.ControlMode = true;

        var door = GetComponent<DoorHandController>();
        if (door != null) door.ControlMode = true;

        if (lockEmotion)
        {
            var emotion = GetComponentInChildren<EmotionalStateHandler>(true);
            if (emotion != null) emotion.Locked = true;
        }

        var names = new HashSet<string>(disableComponentTypes);
        var disabled = new List<string>();
        foreach (var mb in GetComponentsInChildren<MonoBehaviour>(true))
        {
            if (mb == null || mb == this) continue;
            if (names.Contains(mb.GetType().Name) && mb.enabled)
            {
                mb.enabled = false;
                disabled.Add(mb.GetType().Name);
            }
        }

        if (logResult)
            Debug.Log($"[ControlNPC] {name}: control mode ON. Disabled: {(disabled.Count > 0 ? string.Join(", ", disabled) : "nothing")}", this);
    }
}