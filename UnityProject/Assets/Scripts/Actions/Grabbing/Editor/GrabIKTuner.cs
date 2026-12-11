using System;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Tools > Grab IK > Tuner
/// Timeline of arm / lean / crouch / twist for the current target, with draggable phase edges
/// and live sliders for every value that shapes the motion. Edits go straight into the
/// GrabIKTimings asset and the GrabIK component, so they apply immediately in play mode.
/// </summary>
public class GrabIKTuner : EditorWindow
{
    [MenuItem("Tools/Grab IK/Tuner")]
    static void Open() => GetWindow<GrabIKTuner>("Grab IK Tuner");

    GrabIKDebugger dbg;
    SerializedObject soGrab, soTim;
    Vector2 scroll;
    int dragId = -1;
    bool showArm = true, showLean = true, showCrouch = true, showTwist = true, showTrace = true;
    bool fReach = true, fPosture = true, fCrouch = true, fTwist = true, fGeometry = true;

    static readonly Color cArm = new Color(0.35f, 0.7f, 1f), cLean = new Color(0.4f, 1f, 0.4f),
        cCrouch = new Color(1f, 0.6f, 0.2f), cTwist = new Color(0.8f, 0.5f, 1f);

    void OnEnable() { EditorApplication.update += Tick; Selection.selectionChanged += PickFromSelection; PickFromSelection(); }
    void OnDisable() { EditorApplication.update -= Tick; Selection.selectionChanged -= PickFromSelection; }
    void Tick() { if (Application.isPlaying) Repaint(); }
    void OnInspectorUpdate() { Repaint(); SceneView.RepaintAll(); }

    void PickFromSelection()
    {
        if (Selection.activeGameObject == null) return;
        var d = Selection.activeGameObject.GetComponentInParent<GrabIKDebugger>();
        if (d != null) { dbg = d; Repaint(); }
    }

    void OnGUI()
    {
        dbg = (GrabIKDebugger)EditorGUILayout.ObjectField("Debugger", dbg, typeof(GrabIKDebugger), true);
        if (dbg == null)
        {
            if (GUILayout.Button("Find in scene"))
#if UNITY_2022_2_OR_NEWER
                dbg = FindFirstObjectByType<GrabIKDebugger>();
#else
                dbg = FindObjectOfType<GrabIKDebugger>();
#endif
            EditorGUILayout.HelpBox("Add a GrabIKDebugger next to your GrabIK component and select it.", MessageType.Info);
            return;
        }
        if (!dbg.Recompute())
        {
            EditorGUILayout.HelpBox("Assign Grab (with a GrabIKTimings asset) and a Preview Target on the debugger.", MessageType.Warning);
            return;
        }

        var p = dbg.Prediction;
        var g = dbg.grab;

        EditorGUILayout.LabelField(
            $"{dbg.Zone}   d {dbg.Distance:0.00}m   lean {p.requestedLean * 100f:0}%{(p.extraLean ? " → " + p.finalLean * 100f + "%" : "")}   crouch {p.crouchDepth * 100f:0}cm   contact {p.contact:0.00}s{(p.capped ? " (capped)" : "")}",
            EditorStyles.boldLabel);
        if (Application.isPlaying && g.IsReaching)
        {
            var anchor = g.CrouchSettings.hintAnchor != null ? g.CrouchSettings.hintAnchor : g.transform.root;
            float k = g.SpineSettings.maxWeight > 0.001f ? g.LeanWeight / g.SpineSettings.maxWeight : 0f;
            // SampledLeanShoulder already has the crouch drop removed
            Vector3 shift = anchor.InverseTransformDirection(g.SampledLeanShoulder - dbg.RestShoulder);
            string full = k > 0.3f ? (shift / k).ToString("F3") : "(lean too low, wait for more lean)";
            EditorGUILayout.LabelField($"Measured lean shift at full weight (anchor space): {full}   [lean {g.LeanWeight:0.00}]",
                EditorStyles.miniLabel);
        }

        using (new EditorGUILayout.HorizontalScope())
        {
            showArm = Toggle("Arm", showArm, cArm); showLean = Toggle("Lean", showLean, cLean);
            showCrouch = Toggle("Crouch", showCrouch, cCrouch); showTwist = Toggle("Twist", showTwist, cTwist);
            showTrace = GUILayout.Toggle(showTrace, "Live trace", EditorStyles.miniButton);
        }

        DrawGraph(p);

        EditorGUI.BeginChangeCheck();
        float maxT = Mathf.Max(0.1f, p.blendEnd);
        dbg.scrubTime = EditorGUILayout.Slider("Cursor time", dbg.scrubTime, 0f, maxT);
        dbg.followLive = EditorGUILayout.Toggle("Follow live reach (play mode)", dbg.followLive);
        if (EditorGUI.EndChangeCheck()) { EditorUtility.SetDirty(dbg); SceneView.RepaintAll(); }

        EnsureSerialized(g);
        scroll = EditorGUILayout.BeginScrollView(scroll);
        soGrab.Update(); soTim.Update();
        EditorGUI.BeginChangeCheck();

        if (fReach = EditorGUILayout.Foldout(fReach, "Reach timing", true))
        { P(soTim, "reachDuration"); P(soTim, "reachCurve"); P(soTim, "maxReachSettleTime"); P(soTim, "ikBlendOutDuration"); }
        if (fPosture = EditorGUILayout.Foldout(fPosture, "Lean timing + shape", true))
        {
            P(soTim, "leanFirstFraction");
            P(soGrab, "spine.startRatio"); P(soGrab, "spine.maxWeight"); P(soGrab, "spine.reachBonus");
            P(soGrab, "spine.maxForwardAngle"); P(soGrab, "spine.extraDownwardPitch");
        }
        if (fCrouch = EditorGUILayout.Foldout(fCrouch, "Crouch timing + shape", true))
        {
            P(soTim, "crouchStartLeanCompletion"); P(soTim, "crouchDuration"); P(soTim, "crouchCurve");
            P(soGrab, "crouch.minDepth"); P(soGrab, "crouch.maxDepth");
        }
        if (fTwist = EditorGUILayout.Foldout(fTwist, "Twist", true))
        { P(soTim, "twistResponseSpeed"); P(soGrab, "twist.maxWeight"); }
        if (fGeometry = EditorGUILayout.Foldout(fGeometry, "Arm geometry", true))
        { P(soGrab, "spine.armLengthOffset"); P(soGrab, "spine.reachTolerance"); P(soGrab, "spine.settleTolerance"); P(soGrab, "maxArmStretch"); }

        if (EditorGUI.EndChangeCheck())
        {
            soGrab.ApplyModifiedProperties(); soTim.ApplyModifiedProperties();
            SceneView.RepaintAll();
        }
        EditorGUILayout.EndScrollView();

        if (Application.isPlaying)
            EditorGUILayout.HelpBox("Timings asset edits persist after play mode. Values on the GrabIK component revert when you stop: copy the component in play mode and Paste Component Values after.", MessageType.None);
    }

    // ---------------------------------------------------------------------------- graph
    struct Handle { public int id; public float t; public Color col; public string name; }

    void DrawGraph(GrabIKPrediction p)
    {
        var tim = dbg.grab.Timings;
        var cr = dbg.grab.CrouchSettings;
        Rect r = GUILayoutUtility.GetRect(10, 270, GUILayout.ExpandWidth(true));
        var plot = new Rect(r.x + 34, r.y + 14, r.width - 48, r.height - 40);
        EditorGUI.DrawRect(r, new Color(0.13f, 0.13f, 0.13f));

        float tMax = Mathf.Max(p.blendEnd * 1.1f, 0.5f);
        float X(float t) => plot.x + t / tMax * plot.width;
        float Y(float v) => plot.yMax - Mathf.Clamp(v, 0f, 1.05f) * plot.height;

        // grid
        Handles.color = new Color(1f, 1f, 1f, 0.07f);
        for (int i = 0; i <= 4; i++)
        {
            float y = Y(i / 4f);
            Handles.DrawLine(new Vector3(plot.x, y), new Vector3(plot.xMax, y));
            GUI.Label(new Rect(r.x, y - 8, 32, 16), (i / 4f).ToString("0.00"), EditorStyles.miniLabel);
        }
        float tick = tMax > 2f ? 0.5f : tMax > 1f ? 0.25f : 0.1f;
        for (float t = 0f; t <= tMax; t += tick)
        {
            Handles.DrawLine(new Vector3(X(t), plot.y), new Vector3(X(t), plot.yMax));
            GUI.Label(new Rect(X(t) - 14, plot.yMax + 1, 40, 14), t.ToString("0.0#") + "s", EditorStyles.miniLabel);
        }

        // phase bands
        Band(X(0), X(p.reachEnd), plot, new Color(0.35f, 0.7f, 1f, 0.06f));
        if (p.hasLean) Band(X(0), X(p.leanEnd), plot, new Color(0.4f, 1f, 0.4f, 0.07f));
        if (p.crouchNeeded) Band(X(p.crouchStart), X(p.crouchEnd), plot, new Color(1f, 0.6f, 0.2f, 0.10f));
        Band(X(p.contact), X(p.blendEnd), plot, new Color(1f, 1f, 1f, 0.06f));

        // channels
        float crouchMax = Mathf.Max(0.001f, cr.maxDepth);
        if (showArm) Channel(p.arm, 1f, X, Y, cArm, 3f);
        if (showLean) Channel(p.lean, 1f, X, Y, cLean, 3f);
        if (showCrouch) Channel(p.crouch, 1f / crouchMax, X, Y, cCrouch, 3f);
        if (showTwist) Channel(p.twist, 1f, X, Y, cTwist, 3f);

        // live trace
        if (showTrace && dbg.Trace.Count > 1)
        {
            DrawTrace(s => s.arm, 1f, X, Y, cArm, showArm);
            DrawTrace(s => s.lean, 1f, X, Y, cLean, showLean);
            DrawTrace(s => s.crouch, 1f / crouchMax, X, Y, cCrouch, showCrouch);
            DrawTrace(s => s.twist, 1f, X, Y, cTwist, showTwist);
        }

        // draggable phase edges
        var hs = new System.Collections.Generic.List<Handle>
        {
            new Handle { id = 0, t = p.reachEnd, col = cArm, name = "reach" },
            new Handle { id = 4, t = p.blendEnd, col = Color.white, name = "blend end" },
        };
        if (p.hasLean) hs.Add(new Handle { id = 1, t = p.leanEnd, col = cLean, name = "lean" });
        if (p.crouchNeeded && p.hasLean) hs.Add(new Handle { id = 2, t = p.crouchStart, col = cCrouch, name = "crouch start" });
        if (p.crouchNeeded) hs.Add(new Handle { id = 3, t = p.crouchEnd, col = cCrouch, name = "crouch end" });

        var e = Event.current;
        foreach (var h in hs)
        {
            float x = X(h.t);
            var hit = new Rect(x - 5, plot.y, 10, plot.height);
            EditorGUIUtility.AddCursorRect(hit, MouseCursor.ResizeHorizontal);
            Handles.color = dragId == h.id ? Color.white : new Color(h.col.r, h.col.g, h.col.b, 0.9f);
            Handles.DrawDottedLine(new Vector3(x, plot.y), new Vector3(x, plot.yMax), 3f);
            GUI.Label(new Rect(x + 3, plot.y + (h.id % 3) * 12, 110, 14), $"{h.name} {h.t:0.00}s", EditorStyles.miniLabel);
            if (e.type == EventType.MouseDown && e.button == 0 && hit.Contains(e.mousePosition))
            { dragId = h.id; e.Use(); }
        }

        // contact marker
        Handles.color = Color.red;
        Handles.DrawLine(new Vector3(X(p.contact), plot.y), new Vector3(X(p.contact), plot.yMax));
        GUI.Label(new Rect(X(p.contact) + 3, plot.yMax - 16, 90, 14), $"contact {p.contact:0.00}s", EditorStyles.miniLabel);

        // dragging
        if (dragId >= 0 && e.type == EventType.MouseDrag)
        {
            float t = Mathf.Clamp((e.mousePosition.x - plot.x) / plot.width * tMax, 0.02f, tMax * 3f);
            ApplyDrag(dragId, t, p, tim);
            e.Use();
        }
        if (e.type == EventType.MouseUp) dragId = -1;

        // cursor + scrub by clicking empty space
        if (e.type == EventType.MouseDown && e.button == 0 && plot.Contains(e.mousePosition) && dragId < 0)
        { dbg.scrubTime = Mathf.Clamp((e.mousePosition.x - plot.x) / plot.width * tMax, 0f, p.blendEnd); dragId = -2; e.Use(); }
        if (dragId == -2 && e.type == EventType.MouseDrag)
        { dbg.scrubTime = Mathf.Clamp((e.mousePosition.x - plot.x) / plot.width * tMax, 0f, p.blendEnd); e.Use(); }

        dbg.ValuesAtCursor(out float tc, out _, out _, out _, out _);
        Handles.color = Color.yellow;
        Handles.DrawLine(new Vector3(X(tc), plot.y), new Vector3(X(tc), plot.yMax));

        string hint = p.crouchNeeded ? "" : "   (no crouch needed for this target: move the preview target lower/farther to edit crouch timing)";
        GUI.Label(new Rect(r.x + 4, r.yMax - 16, r.width - 8, 16),
            "Drag dotted edges to change timings · click graph to scrub · thin line = live trace" + hint, EditorStyles.miniLabel);
    }

    void ApplyDrag(int id, float t, GrabIKPrediction p, GrabIKTimings tim)
    {
        Undo.RecordObject(tim, "Grab IK timing");
        switch (id)
        {
            case 0: tim.reachDuration = Mathf.Max(0.05f, t); break;
            case 1: tim.leanFirstFraction = Mathf.Clamp(t / Mathf.Max(0.01f, tim.reachDuration), 0.1f, 0.9f); break;
            case 2:
                float x = Mathf.Clamp01(t / Mathf.Max(0.001f, p.leanEnd));
                tim.crouchStartLeanCompletion = x >= 0.999f ? 1f : Mathf.Clamp(Mathf.SmoothStep(0f, 1f, x), 0.1f, 1f);
                break;
            case 3: tim.crouchDuration = Mathf.Max(0.05f, t - p.crouchStart); break;
            case 4: tim.ikBlendOutDuration = Mathf.Max(0.05f, t - p.contact); break;
        }
        EditorUtility.SetDirty(tim);
        SceneView.RepaintAll();
        Repaint();
    }

    // ---------------------------------------------------------------------------- helpers
    static void Band(float x0, float x1, Rect plot, Color c)
        => EditorGUI.DrawRect(new Rect(x0, plot.y, Mathf.Max(1f, x1 - x0), plot.height), c);

    static void Channel(float[] data, float scale, Func<float, float> X, Func<float, float> Y, Color c, float w)
    {
        if (data == null || data.Length < 2) return;
        int stride = Mathf.Max(1, data.Length / 500);
        var pts = new System.Collections.Generic.List<Vector3>();
        for (int i = 0; i < data.Length; i += stride)
            pts.Add(new Vector3(X(i * GrabIKPrediction.Step), Y(data[i] * scale)));
        Handles.color = c;
        Handles.DrawAAPolyLine(w, pts.ToArray());
    }

    void DrawTrace(Func<GrabIKDebugger.TraceSample, float> sel, float scale, Func<float, float> X, Func<float, float> Y, Color c, bool on)
    {
        if (!on) return;
        var pts = new Vector3[dbg.Trace.Count];
        for (int i = 0; i < pts.Length; i++)
            pts[i] = new Vector3(X(dbg.Trace[i].t), Y(sel(dbg.Trace[i]) * scale));
        Handles.color = new Color(1f, 1f, 1f, 0.85f);
        Handles.DrawAAPolyLine(1.5f, pts);
    }

    bool Toggle(string label, bool v, Color c)
    {
        var old = GUI.color; GUI.color = v ? c : Color.gray;
        v = GUILayout.Toggle(v, label, EditorStyles.miniButton);
        GUI.color = old;
        return v;
    }

    void EnsureSerialized(GrabIK g)
    {
        if (soGrab == null || soGrab.targetObject != g) soGrab = new SerializedObject(g);
        if (soTim == null || soTim.targetObject != g.Timings) soTim = new SerializedObject(g.Timings);
    }

    static void P(SerializedObject so, string path)
    {
        var prop = so.FindProperty(path);
        if (prop != null) EditorGUILayout.PropertyField(prop, true);
    }
}
