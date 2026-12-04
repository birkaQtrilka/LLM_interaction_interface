#if UNITY_EDITOR
using System.Collections.Generic;
using System.Globalization;
using UnityEditor;
using UnityEngine;

// Fixes Unreal (Z-up) clips that are played on an additive Animator layer.
// Only models marked through Tools > Animation > Unreal Additive Fix are touched;
// the mark lives in the model importer's userData, so it is kept in the .meta file.
public class UnrealAdditiveFixPostprocessor : AssetPostprocessor
{
    const string Marker = "UnrealAdditiveFix";

    public static bool IsMarked(AssetImporter importer) => TryGetCounterRotation(importer, out _);

    public static bool TryGetCounterRotation(AssetImporter importer, out Vector3 euler)
    {
        euler = new Vector3(-90f, 0f, 0f);
        if (importer == null || string.IsNullOrEmpty(importer.userData)) return false;
        foreach (var token in importer.userData.Split(';'))
        {
            if (!token.StartsWith(Marker)) continue;
            int eq = token.IndexOf('=');
            if (eq > 0)
            {
                var parts = token.Substring(eq + 1).Split(',');
                if (parts.Length == 3
                    && float.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out float x)
                    && float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float y)
                    && float.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out float z))
                    euler = new Vector3(x, y, z);
            }
            return true;
        }
        return false;
    }

    public static void SetMarker(AssetImporter importer, bool enabled, Vector3 euler)
    {
        var tokens = new List<string>();
        if (!string.IsNullOrEmpty(importer.userData))
            foreach (var token in importer.userData.Split(';'))
                if (token.Length > 0 && !token.StartsWith(Marker)) tokens.Add(token);
        if (enabled)
            tokens.Add(string.Format(CultureInfo.InvariantCulture, "{0}={1},{2},{3}", Marker, euler.x, euler.y, euler.z));
        importer.userData = string.Join(";", tokens);
    }

    void OnPostprocessAnimation(GameObject root, AnimationClip clip)
    {
        if (!TryGetCounterRotation(assetImporter, out var euler)) return;

        // Additive layers add the difference from a reference pose. Without one set,
        // offsets are measured from the bind pose, which does not match these clips.
        var settings = AnimationUtility.GetAnimationClipSettings(clip);
        settings.hasAdditiveReferencePose = true;
        settings.additiveReferencePoseClip = clip;
        settings.additiveReferencePoseTime = 0f;
        AnimationUtility.SetAnimationClipSettings(clip, settings);

        foreach (var binding in AnimationUtility.GetCurveBindings(clip))
            if (binding.path.Length == 0 && (binding.propertyName.StartsWith("RootT") || binding.propertyName.StartsWith("RootQ")))
                AnimationUtility.SetEditorCurve(clip, binding, null);

        // On an additive layer Unity applies each bone's position offset rotated by the
        // inverse of the Animator object's local rotation (the -90 X that stands a Z-up
        // rig up), so a forward pelvis lean becomes a lift. Storing the offsets rotated
        // by that rotation cancels it. These clips are wrong on an Override layer.
        var counter = Quaternion.Euler(euler);
        int moved = 0;
        foreach (var path in PositionPaths(clip))
            if (CounterRotatePositions(clip, path, counter)) moved++;
        Debug.Log($"Unreal Additive Fix: counter-rotated position offsets on {moved} bones in {clip.name}.", clip);
    }

    static IEnumerable<string> PositionPaths(AnimationClip clip)
    {
        var paths = new HashSet<string>();
        foreach (var binding in AnimationUtility.GetCurveBindings(clip))
            if (binding.path.Length > 0 && binding.type == typeof(Transform) && binding.propertyName.StartsWith("m_LocalPosition"))
                paths.Add(binding.path);
        return paths;
    }

    static bool CounterRotatePositions(AnimationClip clip, string path, Quaternion counter)
    {
        var bx = EditorCurveBinding.FloatCurve(path, typeof(Transform), "m_LocalPosition.x");
        var by = EditorCurveBinding.FloatCurve(path, typeof(Transform), "m_LocalPosition.y");
        var bz = EditorCurveBinding.FloatCurve(path, typeof(Transform), "m_LocalPosition.z");
        var cx = AnimationUtility.GetEditorCurve(clip, bx);
        var cy = AnimationUtility.GetEditorCurve(clip, by);
        var cz = AnimationUtility.GetEditorCurve(clip, bz);
        if (cx == null || cy == null || cz == null) return false;

        var times = new SortedSet<float>();
        foreach (var c in new[] { cx, cy, cz })
            foreach (var k in c.keys) times.Add(k.time);

        var reference = new Vector3(cx.Evaluate(0f), cy.Evaluate(0f), cz.Evaluate(0f));
        var list = new List<float>(times);
        var xs = new Keyframe[list.Count];
        var ys = new Keyframe[list.Count];
        var zs = new Keyframe[list.Count];
        bool changed = false;
        for (int i = 0; i < list.Count; i++)
        {
            float t = list[i];
            var offset = new Vector3(cx.Evaluate(t), cy.Evaluate(t), cz.Evaluate(t)) - reference;
            if (offset.sqrMagnitude > 1e-10f) changed = true;
            var p = reference + counter * offset;
            xs[i] = new Keyframe(t, p.x);
            ys[i] = new Keyframe(t, p.y);
            zs[i] = new Keyframe(t, p.z);
        }
        if (!changed) return false;

        Linearize(xs);
        Linearize(ys);
        Linearize(zs);
        AnimationUtility.SetEditorCurve(clip, bx, new AnimationCurve(xs));
        AnimationUtility.SetEditorCurve(clip, by, new AnimationCurve(ys));
        AnimationUtility.SetEditorCurve(clip, bz, new AnimationCurve(zs));
        return true;
    }

    static void Linearize(Keyframe[] keys)
    {
        for (int i = 0; i < keys.Length; i++)
        {
            float inSlope = 0f, outSlope = 0f;
            if (i > 0)
            {
                float dt = keys[i].time - keys[i - 1].time;
                if (Mathf.Abs(dt) > 1e-8f) inSlope = (keys[i].value - keys[i - 1].value) / dt;
            }
            if (i < keys.Length - 1)
            {
                float dt = keys[i + 1].time - keys[i].time;
                if (Mathf.Abs(dt) > 1e-8f) outSlope = (keys[i + 1].value - keys[i].value) / dt;
            }
            if (i == 0) inSlope = outSlope;
            if (i == keys.Length - 1) outSlope = inSlope;
            keys[i].inTangent = inSlope;
            keys[i].outTangent = outSlope;
        }
    }
}
#endif
