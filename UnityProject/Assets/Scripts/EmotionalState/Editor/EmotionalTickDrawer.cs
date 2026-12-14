using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Inspector for EmotionalTick: a gradient-style bar where each coloured segment is a group of clips and its
/// width is the chance of that group. Drag the dividers to rebalance, click a segment (or row) to edit its clips.
/// Put this file in an "Editor" folder.
/// </summary>
[CustomPropertyDrawer(typeof(EmotionalTick))]
public class EmotionalTickDrawer : PropertyDrawer
{
    // Serialized field names (see EmotionalTick / EmotionalTickGroup).
    private const string FrequencyField = "<Frequency>k__BackingField";
    private const string GroupsField = "_groups";
    private const string NameField = "_name";
    private const string WeightField = "_weight";
    private const string ColorField = "_color";
    private const string NoTickField = "_noTick";
    private const string ClipsField = "_clips";

    private const float BarHeight = 36f;
    private const float GrabRadius = 5f;
    private const float RowGap = 2f;

    private static readonly int BarControlHint = "EmotionalTickBar".GetHashCode();
    private static readonly Color NoTickGray = new Color(0.42f, 0.42f, 0.45f, 1f);

    // Which group is selected per inspected property (editor-only state, not serialized).
    private static readonly Dictionary<string, int> Selection = new Dictionary<string, int>();

    // Divider drag state. When several dividers sit on the same pixel (zero-width groups between them),
    // the first drag direction decides which one moves.
    private static bool _dragging;
    private static int _dragFirst, _dragLast, _dragIndex = -1;
    private static float _dragStartX;

    private static GUIStyle _barLabel;

    // ------------------------------------------------------------------ height

    public override float GetPropertyHeight(SerializedProperty property, GUIContent label)
    {
        float line = EditorGUIUtility.singleLineHeight;
        float v = EditorGUIUtility.standardVerticalSpacing;
        if (property.serializedObject.isEditingMultipleObjects || !property.isExpanded) return line;

        SerializedProperty groups = property.FindPropertyRelative(GroupsField);
        int n = groups.arraySize;

        float h = line;
        h += v + line; // delay min/max
        h += v + BarHeight;
        if (n > 0) h += v + n * (line + RowGap) - RowGap;
        h += v + line; // add buttons
        if (GetWarning(property) != null) h += v + line * 2f;

        int selected = GetSelected(property, n);
        if (selected >= 0)
        {
            SerializedProperty g = groups.GetArrayElementAtIndex(selected);
            h += v + line; // No Tick toggle
            if (!g.FindPropertyRelative(NoTickField).boolValue)
                h += v + EditorGUI.GetPropertyHeight(g.FindPropertyRelative(ClipsField), true);
        }
        return h;
    }

    // ------------------------------------------------------------------ gui

    public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
    {
        EditorGUI.BeginProperty(position, label, property);
        DrawProperty(position, property, label);
        EditorGUI.EndProperty();
    }

    private static void DrawProperty(Rect position, SerializedProperty property, GUIContent label)
    {
        float line = EditorGUIUtility.singleLineHeight;
        float v = EditorGUIUtility.standardVerticalSpacing;
        var header = new Rect(position.x, position.y, position.width, line);

        if (property.serializedObject.isEditingMultipleObjects)
        {
            EditorGUI.LabelField(header, label, new GUIContent("Multi-object editing is not supported."));
            return;
        }

        property.isExpanded = EditorGUI.Foldout(header, property.isExpanded, label, true);
        if (!property.isExpanded) return;

        int baseIndent = EditorGUI.indentLevel;
        float y = header.yMax + v;

        SerializedProperty groups = property.FindPropertyRelative(GroupsField);
        SerializedProperty freq = property.FindPropertyRelative(FrequencyField);
        int n = groups.arraySize;
        int selected = GetSelected(property, n);

        // Frequency: regular field, indented under the foldout.
        EditorGUI.indentLevel = baseIndent + 1;
        DrawDelayRange(new Rect(position.x, y, position.width, line), freq);
        y += line + v;

        // Everything custom is drawn with explicit rects and no indent.
        Rect indented = EditorGUI.IndentedRect(position);
        float ix = indented.x, iw = indented.width;
        EditorGUI.indentLevel = 0;

        // Distribution bar.
        var bar = new Rect(ix, y, iw, BarHeight);
        y += BarHeight + v;
        selected = DrawBar(bar, groups, selected);

        // Group rows.
        float[] fr = ReadFractions(groups);
        int removeAt = -1, moveFrom = -1, moveTo = -1;
        for (int i = 0; i < n; i++)
        {
            var row = new Rect(ix, y, iw, line);
            DrawRow(row, groups, i, fr, ref selected, ref removeAt, ref moveFrom, ref moveTo);
            y += line + RowGap;
        }
        if (n > 0) y += v - RowGap;

        // Add buttons.
        bool addGroup = false, addNoTick = false;
        float half = (iw - 4f) * 0.5f;
        if (GUI.Button(new Rect(ix, y, half, line), "+ Add Group", EditorStyles.miniButton)) addGroup = true;
        if (GUI.Button(new Rect(ix + half + 4f, y, half, line), "+ Add No-Tick", EditorStyles.miniButton)) addNoTick = true;
        y += line + v;

        // Warning.
        string warning = GetWarning(property);
        if (warning != null)
        {
            EditorGUI.HelpBox(new Rect(ix, y, iw, line * 2f), warning, MessageType.Warning);
            y += line * 2f + v;
        }

        // Structural edits are applied last, and the rest of this pass is skipped; the next repaint redraws.
        if (removeAt >= 0 || moveFrom >= 0 || addGroup || addNoTick)
        {
            if (removeAt >= 0)
            {
                RemoveGroup(groups, removeAt);
                if (removeAt < selected) selected--;
                else if (removeAt == selected) selected = Mathf.Max(0, removeAt - 1);
            }
            else if (moveFrom >= 0)
            {
                groups.MoveArrayElement(moveFrom, moveTo);
                if (selected == moveFrom) selected = moveTo;
                else if (selected == moveTo) selected = moveFrom;
            }
            else
            {
                AddGroup(groups, addNoTick);
                selected = groups.arraySize - 1;
            }

            StoreSelection(property, groups, selected);
            GUI.changed = true;
            EditorGUI.indentLevel = baseIndent;
            return;
        }

        StoreSelection(property, groups, selected);

        // Details of the selected group.
        if (selected >= 0 && selected < n)
        {
            EditorGUI.indentLevel = baseIndent + 1;
            SerializedProperty g = groups.GetArrayElementAtIndex(selected);
            string groupName = g.FindPropertyRelative(NameField).stringValue;
            SerializedProperty noTick = g.FindPropertyRelative(NoTickField);

            EditorGUI.PropertyField(
                new Rect(position.x, y, position.width, line), noTick,
                new GUIContent($"{groupName}: No Tick", "When rolled, nothing plays and the player waits for the next interval."));
            y += line + v;

            if (!noTick.boolValue)
            {
                SerializedProperty clips = g.FindPropertyRelative(ClipsField);
                float ch = EditorGUI.GetPropertyHeight(clips, true);
                EditorGUI.PropertyField(new Rect(position.x, y, position.width, ch), clips,
                    new GUIContent($"Clips: {groupName}", "One of these is picked at random when this group is rolled."), true);
            }
        }

        EditorGUI.indentLevel = baseIndent;
    }

    // ------------------------------------------------------------------ delay range

    /// <summary>
    /// "Delay (s)": [min field] [min/max range slider] [max field], stored in the Vector2 (x = min, y = max).
    /// Rules: min is in [0, max], max is at least min, slider values snap to 0.1s, text fields accept any precision.
    /// The slider scale grows in steps of 10s when max exceeds it; larger values can still be typed.
    /// Invalid stored data is shown clamped/ordered and flagged by GetWarning until it is edited.
    /// </summary>
    private static void DrawDelayRange(Rect rect, SerializedProperty freq)
    {
        const float FieldWidth = 46f;
        const float Gap = 4f;
        const float MinSliderLimit = 30f;

        var label = new GUIContent("Delay (s)", "Min and max seconds between the end of one tick clip and the start of the next.");

        Vector2 raw = freq.vector2Value;
        float min = Mathf.Max(0f, Mathf.Min(raw.x, raw.y));
        float max = Mathf.Max(0f, Mathf.Max(raw.x, raw.y));
        float limit = Mathf.Max(MinSliderLimit, Mathf.Ceil(max / 10f) * 10f);

        EditorGUI.BeginProperty(rect, label, freq);
        Rect body = EditorGUI.PrefixLabel(rect, label);
        int prevIndent = EditorGUI.indentLevel;
        EditorGUI.indentLevel = 0;

        var minRect = new Rect(body.x, body.y, FieldWidth, body.height);
        var maxRect = new Rect(body.xMax - FieldWidth, body.y, FieldWidth, body.height);
        float sliderX = minRect.xMax + Gap;
        var sliderRect = new Rect(sliderX, body.y, Mathf.Max(0f, maxRect.x - Gap - sliderX), body.height);

        float newMin = min, newMax = max;
        bool changed = false;

        // Delayed fields commit on Enter/blur, so typing "12" is never clamped while it is still "1".
        EditorGUI.BeginChangeCheck();
        float typedMin = EditorGUI.DelayedFloatField(minRect, min);
        if (EditorGUI.EndChangeCheck())
        {
            newMin = Mathf.Clamp(typedMin, 0f, max);
            changed = true;
        }

        if (sliderRect.width > 10f)
        {
            float a = min, b = max;
            EditorGUI.BeginChangeCheck();
            EditorGUI.MinMaxSlider(sliderRect, ref a, ref b, 0f, limit);
            if (EditorGUI.EndChangeCheck())
            {
                newMin = Mathf.Round(a * 10f) / 10f;
                newMax = Mathf.Max(newMin, Mathf.Round(b * 10f) / 10f);
                changed = true;
            }
        }

        EditorGUI.BeginChangeCheck();
        float typedMax = EditorGUI.DelayedFloatField(maxRect, max);
        if (EditorGUI.EndChangeCheck())
        {
            newMax = Mathf.Max(typedMax, min);
            changed = true;
        }

        // Tooltips (empty labels draw nothing and do not swallow input).
        GUI.Label(minRect, new GUIContent(string.Empty, "Minimum delay in seconds"));
        GUI.Label(sliderRect, new GUIContent(string.Empty, "Drag the handles to set min and max, or the bar to move the whole range (0.1s steps)."));
        GUI.Label(maxRect, new GUIContent(string.Empty, "Maximum delay in seconds"));

        if (changed) freq.vector2Value = new Vector2(newMin, newMax);

        EditorGUI.indentLevel = prevIndent;
        EditorGUI.EndProperty();
    }

    // ------------------------------------------------------------------ rows

    private static void DrawRow(Rect row, SerializedProperty groups, int i, float[] fr,
        ref int selected, ref int removeAt, ref int moveFrom, ref int moveTo)
    {
        SerializedProperty el = groups.GetArrayElementAtIndex(i);

        if (i == selected)
            EditorGUI.DrawRect(new Rect(row.x - 2f, row.y - 1f, row.width + 4f, row.height + 2f), new Color(0.24f, 0.48f, 0.9f, 0.22f));

        float x = row.x;
        float right = row.xMax;

        var colorRect = new Rect(x, row.y, 34f, row.height);
        x += 38f;

        var removeRect = new Rect(right - 20f, row.y, 20f, row.height); right -= 22f;
        var downRect = new Rect(right - 20f, row.y, 20f, row.height); right -= 22f;
        var upRect = new Rect(right - 20f, row.y, 20f, row.height); right -= 24f;
        var pctSign = new Rect(right - 12f, row.y, 12f, row.height); right -= 12f;
        var pctRect = new Rect(right - 50f, row.y, 50f, row.height); right -= 54f;
        var nameRect = new Rect(x, row.y, Mathf.Max(20f, right - x), row.height);

        EditorGUI.PropertyField(colorRect, el.FindPropertyRelative(ColorField), GUIContent.none);
        EditorGUI.PropertyField(nameRect, el.FindPropertyRelative(NameField), GUIContent.none);

        float shown = Mathf.Round(fr[i] * 1000f) / 10f;
        EditorGUI.BeginChangeCheck();
        float typed = EditorGUI.DelayedFloatField(pctRect, shown);
        if (EditorGUI.EndChangeCheck())
            SetFraction(groups, fr, i, Mathf.Clamp(typed, 0f, 100f) / 100f);
        GUI.Label(pctSign, "%");

        using (new EditorGUI.DisabledScope(i == 0))
            if (GUI.Button(upRect, new GUIContent("↑", "Move up"), EditorStyles.miniButton)) { moveFrom = i; moveTo = i - 1; }
        using (new EditorGUI.DisabledScope(i == groups.arraySize - 1))
            if (GUI.Button(downRect, new GUIContent("↓", "Move down"), EditorStyles.miniButton)) { moveFrom = i; moveTo = i + 1; }
        if (GUI.Button(removeRect, new GUIContent("×", "Remove group"), EditorStyles.miniButton)) removeAt = i;

        // Any press inside the row selects it, even if a field below consumed the event.
        Event e = Event.current;
        if (e.rawType == EventType.MouseDown && row.Contains(e.mousePosition)) selected = i;
    }

    // ------------------------------------------------------------------ bar

    private static int DrawBar(Rect bar, SerializedProperty groups, int selected)
    {
        Event e = Event.current;
        int id = GUIUtility.GetControlID(BarControlHint, FocusType.Passive);
        int n = groups.arraySize;
        float[] fr = ReadFractions(groups);
        bool hasWeight = n > 0 && Sum(fr) > 0f;

        // Segment edges in pixels; divider i (between group i and i+1) sits at edges[i + 1].
        var edges = new float[n + 1];
        edges[0] = bar.x;
        for (int i = 0; i < n; i++) edges[i + 1] = edges[i] + fr[i] * bar.width;

        switch (e.GetTypeForControl(id))
        {
            case EventType.MouseDown:
                {
                    if (e.button != 0 || !hasWeight || !bar.Contains(e.mousePosition)) break;

                    GUI.FocusControl(null);
                    GUIUtility.hotControl = id;
                    _dragStartX = e.mousePosition.x;
                    _dragging = TryFindDivider(edges, e.mousePosition.x, out _dragFirst, out _dragLast);
                    _dragIndex = _dragging && _dragFirst == _dragLast ? _dragFirst : -1;

                    if (!_dragging)
                    {
                        // Last segment with positive width that starts at or before the cursor.
                        for (int i = 0; i < n; i++)
                            if (fr[i] > 0f && e.mousePosition.x >= edges[i]) selected = i;
                    }
                    e.Use();
                    break;
                }

            case EventType.MouseDrag:
                {
                    if (GUIUtility.hotControl != id) break;
                    e.Use();
                    if (!_dragging) break;

                    if (_dragIndex < 0)
                    {
                        float dx = e.mousePosition.x - _dragStartX;
                        if (Mathf.Abs(dx) < 1.5f) break;
                        _dragIndex = dx > 0f ? _dragLast : _dragFirst;
                    }
                    MoveDivider(groups, fr, _dragIndex, (e.mousePosition.x - bar.x) / bar.width, e.shift);
                    break;
                }

            case EventType.MouseUp:
                {
                    if (GUIUtility.hotControl != id) break;
                    GUIUtility.hotControl = 0;
                    _dragging = false;
                    _dragIndex = -1;
                    e.Use();
                    break;
                }

            case EventType.Repaint:
                PaintBar(bar, groups, fr, edges, selected, id, hasWeight);
                break;
        }

        return selected;
    }

    private static void PaintBar(Rect bar, SerializedProperty groups, float[] fr, float[] edges,
        int selected, int controlId, bool hasWeight)
    {
        int n = groups.arraySize;
        if (_barLabel == null)
        {
            _barLabel = new GUIStyle(EditorStyles.miniLabel)
            {
                alignment = TextAnchor.MiddleCenter,
                clipping = TextClipping.Clip,
                wordWrap = false,
                fontStyle = FontStyle.Bold,
            };
        }

        EditorGUI.DrawRect(bar, new Color(0.11f, 0.11f, 0.11f, 1f));

        if (!hasWeight)
        {
            _barLabel.normal.textColor = new Color(0.7f, 0.7f, 0.7f, 1f);
            GUI.Label(bar, n == 0 ? "No groups" : "All weights are 0", _barLabel);
            DrawOutline(bar, 1f, new Color(0f, 0f, 0f, 0.6f));
            return;
        }

        Rect selectedRect = Rect.zero;
        for (int i = 0; i < n; i++)
        {
            float w = edges[i + 1] - edges[i];
            if (w < 0.5f) continue;

            var seg = new Rect(edges[i], bar.y, w, bar.height);
            SerializedProperty el = groups.GetArrayElementAtIndex(i);
            Color c = el.FindPropertyRelative(ColorField).colorValue;
            c.a = 1f;
            EditorGUI.DrawRect(seg, c);

            // No-tick groups get vertical stripes so they read differently from clip groups.
            if (el.FindPropertyRelative(NoTickField).boolValue)
            {
                for (float sx = seg.x + 3f; sx < seg.xMax - 1f; sx += 6f)
                    EditorGUI.DrawRect(new Rect(sx, seg.y, Mathf.Min(2f, seg.xMax - sx), seg.height), new Color(0f, 0f, 0f, 0.18f));
            }

            if (i > 0) EditorGUI.DrawRect(new Rect(seg.x - 0.5f, seg.y, 1f, seg.height), new Color(0f, 0f, 0f, 0.5f));

            if (w >= 26f)
            {
                string pct = (fr[i] * 100f).ToString("0.#") + "%";
                string text = w >= 60f ? el.FindPropertyRelative(NameField).stringValue + "\n" + pct : pct;
                float lum = c.r * 0.299f + c.g * 0.587f + c.b * 0.114f;
                _barLabel.normal.textColor = lum > 0.55f ? Color.black : Color.white;
                GUI.Label(seg, text, _barLabel);
            }

            if (i == selected) selectedRect = seg;
        }

        if (selectedRect.width > 0f) DrawOutline(selectedRect, 2f, Color.white);
        DrawOutline(bar, 1f, new Color(0f, 0f, 0f, 0.6f));

        // Divider grips.
        for (int i = 0; i < n - 1; i++)
        {
            float x = edges[i + 1];
            bool active = GUIUtility.hotControl == controlId && _dragging && i == _dragIndex;
            var grip = new Rect(x - 3f, bar.y + bar.height * 0.2f, 6f, bar.height * 0.6f);
            EditorGUI.DrawRect(new Rect(grip.x - 1f, grip.y - 1f, grip.width + 2f, grip.height + 2f), new Color(0f, 0f, 0f, 0.75f));
            EditorGUI.DrawRect(grip, active ? new Color(1f, 0.85f, 0.3f, 1f) : new Color(0.95f, 0.95f, 0.95f, 1f));
            EditorGUIUtility.AddCursorRect(new Rect(x - GrabRadius, bar.y, GrabRadius * 2f, bar.height), MouseCursor.ResizeHorizontal);
        }

        if (GUIUtility.hotControl == controlId && _dragging)
            EditorGUIUtility.AddCursorRect(new Rect(bar.x - 2000f, bar.y - 2000f, bar.width + 4000f, bar.height + 4000f), MouseCursor.ResizeHorizontal);
    }

    private static void DrawOutline(Rect r, float t, Color c)
    {
        EditorGUI.DrawRect(new Rect(r.x, r.y, r.width, t), c);
        EditorGUI.DrawRect(new Rect(r.x, r.yMax - t, r.width, t), c);
        EditorGUI.DrawRect(new Rect(r.x, r.y + t, t, r.height - 2f * t), c);
        EditorGUI.DrawRect(new Rect(r.xMax - t, r.y + t, t, r.height - 2f * t), c);
    }

    /// <summary>Finds the divider nearest the cursor. All dividers stacked on the same pixel are returned as first..last.</summary>
    private static bool TryFindDivider(float[] edges, float mouseX, out int first, out int last)
    {
        first = last = -1;
        int dividers = edges.Length - 2; // n - 1
        int best = -1;
        float bestDist = GrabRadius + 0.01f;
        for (int i = 0; i < dividers; i++)
        {
            float d = Mathf.Abs(edges[i + 1] - mouseX);
            if (d < bestDist) { bestDist = d; best = i; }
        }
        if (best < 0) return false;

        first = last = best;
        for (int i = 0; i < dividers; i++)
        {
            if (Mathf.Abs(edges[i + 1] - edges[best + 1]) < 0.75f)
            {
                first = Mathf.Min(first, i);
                last = Mathf.Max(last, i);
            }
        }
        return true;
    }

    /// <summary>Moves the boundary between group i and i+1; only those two groups change. Snaps to 1% (0.1% with Shift).</summary>
    private static void MoveDivider(SerializedProperty groups, float[] fr, int i, float mouseFraction, bool fine)
    {
        if (i < 0 || i + 1 >= fr.Length) return;

        float before = 0f;
        for (int k = 0; k < i; k++) before += fr[k];
        float pair = fr[i] + fr[i + 1];

        float step = fine ? 0.001f : 0.01f;
        float edge = Mathf.Round(mouseFraction / step) * step;
        edge = Mathf.Clamp(edge, before, before + pair);

        fr[i] = Mathf.Max(0f, edge - before);
        fr[i + 1] = Mathf.Max(0f, pair - fr[i]);
        WriteFractions(groups, fr);
    }

    // ------------------------------------------------------------------ data helpers

    /// <summary>Weights normalised to sum 1 (all zeros if every weight is 0).</summary>
    private static float[] ReadFractions(SerializedProperty groups)
    {
        int n = groups.arraySize;
        var result = new float[n];
        float total = 0f;
        for (int i = 0; i < n; i++)
        {
            float w = groups.GetArrayElementAtIndex(i).FindPropertyRelative(WeightField).floatValue;
            if (!(w > 0f)) w = 0f;
            result[i] = w;
            total += w;
        }
        if (total > 0f)
            for (int i = 0; i < n; i++) result[i] /= total;
        return result;
    }

    private static void WriteFractions(SerializedProperty groups, float[] fr)
    {
        for (int i = 0; i < fr.Length; i++)
            groups.GetArrayElementAtIndex(i).FindPropertyRelative(WeightField).floatValue = fr[i];
    }

    private static float Sum(float[] a)
    {
        float s = 0f;
        foreach (float f in a) s += f;
        return s;
    }

    /// <summary>Sets one group's share and scales the others proportionally to fill the rest.</summary>
    private static void SetFraction(SerializedProperty groups, float[] fr, int index, float value)
    {
        int n = fr.Length;
        value = Mathf.Clamp01(value);

        if (n == 1)
        {
            fr[0] = 1f;
        }
        else
        {
            float others = 0f;
            for (int k = 0; k < n; k++) if (k != index) others += fr[k];
            float remaining = 1f - value;
            for (int k = 0; k < n; k++)
            {
                if (k == index) continue;
                fr[k] = others > 1e-5f ? fr[k] / others * remaining : remaining / (n - 1);
            }
            fr[index] = value;
        }
        WriteFractions(groups, fr);
    }

    private static void AddGroup(SerializedProperty groups, bool noTick)
    {
        float[] fr = ReadFractions(groups);
        int index = groups.arraySize;
        groups.InsertArrayElementAtIndex(index); // copies the previous element when there is one, so reset everything

        SerializedProperty el = groups.GetArrayElementAtIndex(index);
        el.FindPropertyRelative(NameField).stringValue = noTick ? "No Tick" : "Group " + (index + 1);
        el.FindPropertyRelative(NoTickField).boolValue = noTick;
        el.FindPropertyRelative(ColorField).colorValue = noTick ? NoTickGray : GroupColor(index);
        el.FindPropertyRelative(ClipsField).arraySize = 0;

        // The new group takes an even share; existing groups keep their relative proportions.
        float share = 1f / (index + 1);
        float sum = Sum(fr);
        for (int k = 0; k < index; k++)
        {
            float f = sum > 0f ? fr[k] * (1f - share) : (1f - share) / index;
            groups.GetArrayElementAtIndex(k).FindPropertyRelative(WeightField).floatValue = f;
        }
        el.FindPropertyRelative(WeightField).floatValue = share;
    }

    private static void RemoveGroup(SerializedProperty groups, int index)
    {
        groups.DeleteArrayElementAtIndex(index);
        WriteFractions(groups, ReadFractions(groups)); // remaining groups re-fill 100%
    }

    private static Color GroupColor(int index)
    {
        return Color.HSVToRGB((index * 0.61803f) % 1f, 0.55f, 0.85f);
    }

    private static int CountClips(SerializedProperty clips)
    {
        int count = 0;
        for (int i = 0; i < clips.arraySize; i++)
            if (clips.GetArrayElementAtIndex(i).objectReferenceValue != null) count++;
        return count;
    }

    private static string GetWarning(SerializedProperty tick)
    {
        // Mirrors what EmotionalTick.NextDelay() does with bad data.
        Vector2 delay = tick.FindPropertyRelative(FrequencyField).vector2Value;
        if (delay.x < 0f || delay.y < 0f) return "Delay has a negative value; it is clamped to 0 at runtime.";
        if (delay.x > delay.y) return "Delay min is greater than max; the values are swapped at runtime.";
        if (delay.y <= 0f) return "Delay max is 0: ticks would fire back-to-back with no pause.";

        SerializedProperty groups = tick.FindPropertyRelative(GroupsField);
        int n = groups.arraySize;
        if (n == 0) return "No groups: no ticks will play for this emotion.";

        float total = 0f;
        string emptyGroup = null;
        for (int i = 0; i < n; i++)
        {
            SerializedProperty el = groups.GetArrayElementAtIndex(i);
            float w = Mathf.Max(0f, el.FindPropertyRelative(WeightField).floatValue);
            total += w;
            if (w > 0f && emptyGroup == null
                && !el.FindPropertyRelative(NoTickField).boolValue
                && CountClips(el.FindPropertyRelative(ClipsField)) == 0)
                emptyGroup = el.FindPropertyRelative(NameField).stringValue;
        }

        if (total <= 0f) return "All weights are 0: no ticks will play.";
        if (emptyGroup != null) return $"'{emptyGroup}' has no clips, so it behaves like a No-Tick group.";
        return null;
    }

    // ------------------------------------------------------------------ selection

    private static string Key(SerializedProperty p)
    {
        return p.serializedObject.targetObject.GetEntityId() + ":" + p.propertyPath;
    }

    private static int GetSelected(SerializedProperty property, int n)
    {
        if (n == 0) return -1;
        Selection.TryGetValue(Key(property), out int s);
        return Mathf.Clamp(s, 0, n - 1);
    }

    private static void StoreSelection(SerializedProperty property, SerializedProperty groups, int selected)
    {
        if (selected < 0 || selected >= groups.arraySize) return;

        string key = Key(property);
        if (Selection.TryGetValue(key, out int previous) && previous == selected) return;

        Selection[key] = selected;
        // Open the clip list of a newly selected group so its clips are visible straight away.
        groups.GetArrayElementAtIndex(selected).FindPropertyRelative(ClipsField).isExpanded = true;
    }
}