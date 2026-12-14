using System;
using UnityEngine;

/// <summary>
/// One slice of the tick distribution: a weight plus a pool of clips.
/// When the group is rolled, one clip from its pool is picked at random.
/// A "No Tick" group (or a group without clips) plays nothing when rolled.
/// </summary>
[Serializable]
public class EmotionalTickGroup
{
    // NOTE: the field names are referenced by name from EmotionalTickDrawer (editor). Rename both together.
    [SerializeField] private string _name = "Group";
    [SerializeField, Min(0f)] private float _weight = 1f;
    [SerializeField] private Color _color = new Color(0.35f, 0.6f, 0.9f, 1f);
    [Tooltip("When rolled, no clip plays and the player simply waits for the next interval. Clips are ignored.")]
    [SerializeField] private bool _noTick;
    [Tooltip("Non-looping clips, one is picked at random when this group is rolled.")]
    [SerializeField] private AnimationClip[] _clips;

    public EmotionalTickGroup() { }

    public EmotionalTickGroup(string name, float weight, AnimationClip[] clips)
    {
        _name = name;
        _weight = weight;
        _clips = clips;
    }

    public string Name => _name;
    public Color Color => _color;
    public bool IsNoTick => _noTick;
    public AnimationClip[] Clips => _clips;

    /// <summary>Relative weight. Does not need to sum to 1 across groups.</summary>
    public float Weight => _weight > 0f ? _weight : 0f; // also maps NaN to 0

    public bool HasClips
    {
        get
        {
            if (_noTick || _clips == null) return false;
            foreach (var c in _clips) if (c != null) return true;
            return false;
        }
    }

    /// <summary>Random clip from this group, avoiding an immediate repeat of <paramref name="last"/> when there is a choice.
    /// Null for No-Tick groups or groups without clips.</summary>
    public AnimationClip Pick(AnimationClip last)
    {
        if (_noTick || _clips == null || _clips.Length == 0) return null;

        for (int i = 0; i < 4; i++)
        {
            var c = _clips[UnityEngine.Random.Range(0, _clips.Length)];
            if (c != null && (c != last || _clips.Length == 1)) return c;
        }

        // Unlucky rolls or null entries: prefer anything that isn't a repeat, then accept a repeat.
        foreach (var c in _clips) if (c != null && c != last) return c;
        foreach (var c in _clips) if (c != null) return c;
        return null;
    }
}