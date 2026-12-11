using System.Collections.Generic;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

[CustomEditor(typeof(UseInteractable))]
public class UseInteractableEditor : Editor
{
    private SerializedProperty _standaloneProfile;
    private SerializedProperty _targetCategories;
    private SerializedProperty _interactionPoint;
    private SerializedProperty _heldProfile;
    private SerializedProperty _responseAnimator;
    private SerializedProperty _responseTrigger;
    private SerializedProperty _responseTiming;

    private Editor _standaloneProfileEditor;
    private Editor _heldProfileEditor;

    private bool _editStandaloneInline;
    private bool _editHeldInline;
    private bool _showMatchingTargets;

    private void OnEnable()
    {
        _standaloneProfile = serializedObject.FindProperty("_standaloneProfile");
        _targetCategories = serializedObject.FindProperty("_targetCategories");
        _interactionPoint = serializedObject.FindProperty("_interactionPoint");
        _heldProfile = serializedObject.FindProperty("_heldProfile");
        _responseAnimator = serializedObject.FindProperty("_responseAnimator");
        _responseTrigger = serializedObject.FindProperty("_responseTrigger");
        _responseTiming = serializedObject.FindProperty("_responseTiming");
    }

    private void OnDisable()
    {
        if (_standaloneProfileEditor != null) DestroyImmediate(_standaloneProfileEditor);
        if (_heldProfileEditor != null) DestroyImmediate(_heldProfileEditor);
    }

    public override void OnInspectorGUI()
    {
        serializedObject.Update();
        var interactable = (UseInteractable)target;

        DrawTargetSection(interactable);
        EditorGUILayout.Space(6);
        DrawHeldToolSection(interactable);
        EditorGUILayout.Space(6);
        DrawSummarySection(interactable);

        serializedObject.ApplyModifiedProperties();
    }

    private void DrawTargetSection(UseInteractable interactable)
    {
        EditorGUILayout.BeginVertical(EditorStyles.helpBox);
        EditorGUILayout.LabelField("As a Target (Scene Object)", EditorStyles.boldLabel);
        EditorGUILayout.LabelField(
            "Configure how NPCs interact WITH this object when it is targeted.",
            EditorStyles.wordWrappedMiniLabel);
        EditorGUILayout.Space(4);

        EditorGUILayout.PropertyField(_standaloneProfile, new GUIContent(
            "Direct Use Profile",
            "Used when 'use <this>' is run empty-handed or with an unrelated held item."));

        var standalone = _standaloneProfile.objectReferenceValue as UseInteractionProfile;
        if (standalone != null)
        {
            string motionErr = standalone.ValidateMotion();
            if (motionErr != null)
                EditorGUILayout.HelpBox(motionErr, MessageType.Error);

            DrawInlineProfileEditor("Edit Direct Use Profile", standalone, ref _editStandaloneInline, ref _standaloneProfileEditor);
        }

        EditorGUILayout.PropertyField(_targetCategories, new GUIContent(
            "I Am Target Category",
            "What kind of target this object is (e.g. NPC, Door). Held tools that accept these categories can be used ON this object."),
            true);

        bool canBeTargeted = standalone != null || (interactable.TargetCategories != null && interactable.TargetCategories.Count > 0);
        if (canBeTargeted)
        {
            EditorGUILayout.PropertyField(_interactionPoint, new GUIContent(
                "Interaction Point (IK)",
                "Optional target Transform for ReachIK. Defaults to child 'GrabSpot' or this root."));
        }

        EditorGUILayout.EndVertical();
    }

    private void DrawHeldToolSection(UseInteractable interactable)
    {
        EditorGUILayout.BeginVertical(EditorStyles.helpBox);
        EditorGUILayout.LabelField("As a Held Tool (In NPC Hand)", EditorStyles.boldLabel);
        EditorGUILayout.LabelField(
            "Configure how this object behaves when an NPC holds it and runs 'use'.",
            EditorStyles.wordWrappedMiniLabel);
        EditorGUILayout.Space(4);

        EditorGUILayout.PropertyField(_heldProfile, new GUIContent(
            "Held Use Profile",
            "Used when this object is held in hand and used on a compatible target or on itself."));

        var held = _heldProfile.objectReferenceValue as UseInteractionProfile;
        if (held != null)
        {
            string motionErr = held.ValidateMotion();
            if (motionErr != null)
                EditorGUILayout.HelpBox(motionErr, MessageType.Error);

            if (!held.CanUseOnSelf && (held.AcceptedCategories == null || held.AcceptedCategories.Length == 0))
                EditorGUILayout.HelpBox(
                    "This Held Profile has neither 'Can Use On Self' nor any 'Accepted Target Categories', so it can never match a target.",
                    MessageType.Warning);

            DrawInlineProfileEditor("Edit Held Use Profile", held, ref _editHeldInline, ref _heldProfileEditor);
        }

        EditorGUILayout.Space(4);
        DrawAnimatorSection(interactable, held);
        EditorGUILayout.EndVertical();
    }

    private void DrawAnimatorSection(UseInteractable interactable, UseInteractionProfile held)
    {
        var standalone = _standaloneProfile.objectReferenceValue as UseInteractionProfile;
        bool canBeTargeted = standalone != null || (interactable.TargetCategories != null && interactable.TargetCategories.Count > 0);

        EditorGUILayout.LabelField("Object Animation Response", EditorStyles.boldLabel);
        EditorGUILayout.PropertyField(_responseAnimator, new GUIContent(
            "Response Animator",
            "Animator on this object. Required if used as a Held Tool; optional if used as a Target."));

        var anim = _responseAnimator.objectReferenceValue as Animator;

        // Held-tool trigger check
        if (held != null)
        {
            if (anim == null)
            {
                EditorGUILayout.HelpBox(
                    $"Held items require a Response Animator with Trigger '{held.HeldItemTrigger}'.",
                    MessageType.Error);
            }
            else if (!EditorHasTrigger(anim, held.HeldItemTrigger))
            {
                EditorGUILayout.HelpBox(
                    $"Response Animator '{anim.name}' is missing Trigger '{held.HeldItemTrigger}' (set on '{held.name}').",
                    MessageType.Error);
            }
        }

        // Target response fields only shown if this object can actually act as a target
        if (canBeTargeted && anim != null)
        {
            EditorGUILayout.PropertyField(_responseTrigger, new GUIContent(
                "Target Response Trigger",
                "Trigger fired when this object is the TARGET of a use (leave empty if only held)."));
            EditorGUILayout.PropertyField(_responseTiming, new GUIContent(
                "Target Response Timing"));

            if (!string.IsNullOrWhiteSpace(_responseTrigger.stringValue) && !EditorHasTrigger(anim, _responseTrigger.stringValue))
            {
                EditorGUILayout.HelpBox(
                    $"Response Animator '{anim.name}' has no Trigger '{_responseTrigger.stringValue}'.",
                    MessageType.Warning);
            }
        }
    }

    private void DrawSummarySection(UseInteractable interactable)
    {
        EditorGUILayout.BeginVertical(EditorStyles.helpBox);
        EditorGUILayout.LabelField("Resolved Summary", EditorStyles.boldLabel);

        string direct = interactable.StandaloneProfile != null ? $"Yes ({interactable.StandaloneProfile.name})" : "No";
        string cats = FormatCategories(interactable.TargetCategories);
        EditorGUILayout.LabelField("Direct Use (Empty-Handed):", direct);
        EditorGUILayout.LabelField("Targetable By Tools For:", cats);

        if (interactable.HeldProfile != null)
        {
            var hp = interactable.HeldProfile;
            var targets = new List<string>();
            if (hp.CanUseOnSelf) targets.Add("Self");
            if (hp.AcceptedCategories != null)
                foreach (var c in hp.AcceptedCategories)
                    if (c != null) targets.Add(c.name);

            EditorGUILayout.LabelField("When Held, Usable On:", targets.Count > 0 ? string.Join(", ", targets) : "Nothing");

            if (interactable.gameObject.scene.IsValid())
            {
                _showMatchingTargets = EditorGUILayout.Foldout(_showMatchingTargets, "Preview Matching Scene Targets", true);
                if (_showMatchingTargets)
                {
                    EditorGUI.indentLevel++;
                    var matches = UseInteractionResolver.GetUsableTargets(interactable.transform);
                    if (matches.Count == 0)
                        EditorGUILayout.LabelField("No matching targets currently active in scene.", EditorStyles.miniLabel);
                    else
                        foreach (var m in matches)
                            EditorGUILayout.ObjectField(m.gameObject, typeof(GameObject), true);
                    EditorGUI.indentLevel--;
                }
            }
        }

        EditorGUILayout.EndVertical();
    }

    private static void DrawInlineProfileEditor(string label, UseInteractionProfile profile, ref bool foldout, ref Editor cachedEditor)
    {
        foldout = EditorGUILayout.Foldout(foldout, label, true);
        if (!foldout) return;

        EditorGUI.indentLevel++;
        EditorGUILayout.BeginVertical(EditorStyles.helpBox);
        CreateCachedEditor(profile, null, ref cachedEditor);
        cachedEditor.OnInspectorGUI();
        EditorGUILayout.EndVertical();
        EditorGUI.indentLevel--;
    }

    private static string FormatCategories(IReadOnlyList<UseTargetCategory> categories)
    {
        if (categories == null || categories.Count == 0) return "None";
        var names = new List<string>();
        foreach (var c in categories)
            if (c != null) names.Add(c.name);
        return names.Count > 0 ? string.Join(", ", names) : "None";
    }

    private static bool EditorHasTrigger(Animator animator, string trigger)
    {
        if (animator == null || string.IsNullOrWhiteSpace(trigger)) return false;
        if (Application.isPlaying) return UseInteractable.HasTrigger(animator, trigger);

        var runtime = animator.runtimeAnimatorController;
        if (runtime is AnimatorOverrideController over) runtime = over.runtimeAnimatorController;
        var controller = runtime as AnimatorController;
        if (controller == null) return false;

        foreach (var p in controller.parameters)
            if (p.name == trigger && p.type == AnimatorControllerParameterType.Trigger)
                return true;

        return false;
    }
}