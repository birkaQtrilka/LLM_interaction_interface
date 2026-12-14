using System;
using UnityEngine;

[CreateAssetMenu(fileName = "EmotionalState", menuName = "NPC/Emotional State")]
public class EmotionalStateSO : ScriptableObject
{
    [field: SerializeField, Range(-1f, 1f)] public float Arousal { get; private set; }
    [field: SerializeField, Range(-1f, 1f)] public float Valence { get; private set; }
    [field: SerializeField] public EmotionalTick Ticks { get; private set; }
}

[Serializable]
public class EmotionalTick : ISerializationCallbackReceiver
{
    [Tooltip("Min and max seconds between the end of one tick clip and the start of the next.")]
    [field: SerializeField] public Vector2 Frequency { get; private set; } = new Vector2(4f, 10f);

    [Tooltip("Weighted groups. Each interval one group is rolled by weight, then one of its clips is picked at random.")]
    [SerializeField] private EmotionalTickGroup[] _groups = new EmotionalTickGroup[0];

    /// <summary>
    /// Legacy flat clip list. Kept ONLY so existing assets keep their data (the property name determines the
    /// serialized field name, so do not rename it). Migrated into a single group on load, see OnAfterDeserialize.
    /// </summary>
    [field: SerializeField, HideInInspector] private AnimationClip[] Clips { get; set; }

    public EmotionalTickGroup[] Groups => _groups;

    /// <summary>True if at least one group can actually play a clip.</summary>
    public bool HasClips
    {
        get
        {
            if (_groups == null) return false;
            foreach (var g in _groups)
                if (g != null && g.Weight > 0f && g.HasClips) return true;
            return false;
        }
    }

    public float NextDelay()
    {
        float min = Mathf.Max(0f, Mathf.Min(Frequency.x, Frequency.y));
        float max = Mathf.Max(0f, Mathf.Max(Frequency.x, Frequency.y));
        return UnityEngine.Random.Range(min, max);
    }

    /// <summary>
    /// Rolls a group by weight, then a clip inside it. Returns null when a No-Tick group is rolled
    /// (the caller just waits for the next interval). Avoids an immediate repeat of <paramref name="last"/>
    /// when the rolled group has a choice.
    /// </summary>
    public AnimationClip Pick(AnimationClip last)
    {
        var group = PickGroup();
        return group != null ? group.Pick(last) : null;
    }

    private EmotionalTickGroup PickGroup()
    {
        if (_groups == null || _groups.Length == 0) return null;

        float total = 0f;
        foreach (var g in _groups)
            if (g != null) total += g.Weight;
        if (total <= 0f) return null;

        float roll = UnityEngine.Random.Range(0f, total);
        EmotionalTickGroup lastWeighted = null;
        foreach (var g in _groups)
        {
            if (g == null || g.Weight <= 0f) continue;
            lastWeighted = g;
            roll -= g.Weight;
            if (roll < 0f) return g;
        }

        // Floating point fall-through (roll == total): the last group with weight.
        return lastWeighted;
    }

    void ISerializationCallbackReceiver.OnBeforeSerialize() { }

    // Migrates assets made before groups existed: the old flat list becomes one group at 100%.
    void ISerializationCallbackReceiver.OnAfterDeserialize()
    {
        if (Clips == null || Clips.Length == 0) return;
        if (_groups != null && _groups.Length > 0) return;

        _groups = new[] { new EmotionalTickGroup("Ticks", 1f, Clips) };
        Clips = null;
    }
}