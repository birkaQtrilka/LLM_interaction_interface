using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

[CustomEditor(typeof(UseInteractionProfile), true)]
public class UseInteractionProfileEditor : Editor
{
    private static readonly HashSet<string> RuleFields = new HashSet<string>
    {
        "_canUseOnSelf", "_acceptedCategories", "_consumesHeldItem"
    };

    private SerializedProperty _canUseOnSelf;
    private SerializedProperty _acceptedCategories;
    private SerializedProperty _consumesHeldItem;
    private bool _showHeldRules;

    private void OnEnable()
    {
        _canUseOnSelf = serializedObject.FindProperty("_canUseOnSelf");
        _acceptedCategories = serializedObject.FindProperty("_acceptedCategories");
        _consumesHeldItem = serializedObject.FindProperty("_consumesHeldItem");

        _showHeldRules = ((UseInteractionProfile)target).HasHeldRulesConfigured;
    }

    public override void OnInspectorGUI()
    {
        serializedObject.Update();
        var profile = (UseInteractionProfile)target;

        EditorGUILayout.BeginVertical(EditorStyles.helpBox);
        EditorGUILayout.LabelField($"Behavior ({target.GetType().Name})", EditorStyles.boldLabel);

        // Every field of the concrete subclass, except the shared rule fields drawn below
        var it = serializedObject.GetIterator();
        bool enterChildren = true;
        while (it.NextVisible(enterChildren))
        {
            enterChildren = false;
            if (it.propertyPath == "m_Script" || RuleFields.Contains(it.propertyPath)) continue;
            EditorGUILayout.PropertyField(it, true);
        }

        string err = profile.Validate();
        if (err != null)
            EditorGUILayout.HelpBox(err, MessageType.Error);

        EditorGUILayout.EndVertical();
        EditorGUILayout.Space(4);

        EditorGUILayout.BeginVertical(EditorStyles.helpBox);
        _showHeldRules = EditorGUILayout.Foldout(_showHeldRules, "Held Item Rules (Only for Held Profiles)", true, EditorStyles.foldoutHeader);
        if (_showHeldRules)
        {
            EditorGUILayout.LabelField(
                "Ignored when this asset is used as a Direct/Standalone Profile.",
                EditorStyles.wordWrappedMiniLabel);
            EditorGUILayout.Space(2);

            EditorGUILayout.PropertyField(_canUseOnSelf);
            EditorGUILayout.PropertyField(_acceptedCategories, new GUIContent("Accepted Target Categories"), true);
            EditorGUILayout.PropertyField(_consumesHeldItem);
        }
        EditorGUILayout.EndVertical();

        serializedObject.ApplyModifiedProperties();
    }
}