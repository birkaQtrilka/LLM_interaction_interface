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
    [Tooltip("Keep RigBuilder, GrabIK and LookAtIK running but in their own control mode (fixed reach point, no lean/crouch/twist, no head look). Off = disable them entirely like before.")]
    [SerializeField] private bool keepReachRig = true;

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
            EmotionalTickPlayer tick = GetComponentInChildren<EmotionalTickPlayer>(true);
            if (tick != null) tick.controlMode = true;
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

        if (keepReachRig)
        {
            foreach (var g in GetComponentsInChildren<GrabIK>(true)) g.ControlMode = true;
            foreach (var l in GetComponentsInChildren<LookAtIK>(true)) l.ControlMode = true;
            names.Remove("RigBuilder");
            names.Remove("GrabIK");
            names.Remove("LookAtIK");
        }

        if (logResult)
            Debug.Log($"[ControlNPC] {name}: control mode ON. Disabled: {(disabled.Count > 0 ? string.Join(", ", disabled) : "nothing")}", this);
    }
}