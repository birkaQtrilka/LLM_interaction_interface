using UnityEditor;
using UnityEngine;

[CustomEditor(typeof(UseInteractionProfile))]
public class UseInteractionProfileEditor : Editor
{
    private SerializedProperty _motion;
    private SerializedProperty _npcClip;
    private SerializedProperty _speed;
    private SerializedProperty _contactTime;
    private SerializedProperty _reachProfile;
    private SerializedProperty _reachTimings;

    private SerializedProperty _canUseOnSelf;
    private SerializedProperty _acceptedCategories;
    private SerializedProperty _heldItemTrigger;
    private SerializedProperty _heldItemTiming;
    private SerializedProperty _consumesHeldItem;
    private SerializedProperty _reachTargetMode;
    private SerializedProperty _postReachNpcClip;

    private bool _showHeldRules;

    private void OnEnable()
    {
        _motion = serializedObject.FindProperty("_motion");
        _npcClip = serializedObject.FindProperty("_npcClip");
        _speed = serializedObject.FindProperty("_speed");
        _contactTime = serializedObject.FindProperty("_contactTime");
        _reachProfile = serializedObject.FindProperty("_reachProfile");
        _reachTimings = serializedObject.FindProperty("_reachTimings");

        _canUseOnSelf = serializedObject.FindProperty("_canUseOnSelf");
        _acceptedCategories = serializedObject.FindProperty("_acceptedCategories");
        _heldItemTrigger = serializedObject.FindProperty("_heldItemTrigger");
        _heldItemTiming = serializedObject.FindProperty("_heldItemTiming");
        _consumesHeldItem = serializedObject.FindProperty("_consumesHeldItem");
        _reachTargetMode = serializedObject.FindProperty("_reachTargetMode");
        _postReachNpcClip = serializedObject.FindProperty("_postReachNpcClip");

        var profile = (UseInteractionProfile)target;
        _showHeldRules = profile.HasHeldRulesConfigured;
    }

    public override void OnInspectorGUI()
    {
        serializedObject.Update();
        var profile = (UseInteractionProfile)target;

        EditorGUILayout.BeginVertical(EditorStyles.helpBox);
        EditorGUILayout.LabelField("NPC Motion", EditorStyles.boldLabel);
        EditorGUILayout.PropertyField(_motion);

        var motion = (UseMotion)_motion.enumValueIndex;
        if (motion == UseMotion.Clip)
        {
            EditorGUILayout.PropertyField(_npcClip);
            EditorGUILayout.PropertyField(_speed);
            EditorGUILayout.PropertyField(_contactTime);
        }
        else
        {
            EditorGUILayout.PropertyField(_reachProfile);
            EditorGUILayout.PropertyField(_reachTargetMode);
            EditorGUILayout.PropertyField(_reachTimings);
            EditorGUILayout.PropertyField(_postReachNpcClip, new GUIContent("Post-Reach NPC Clip (Optional)"));
            EditorGUILayout.PropertyField(_speed);
        }

        string err = profile.ValidateMotion();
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
            EditorGUILayout.PropertyField(_heldItemTrigger);
            EditorGUILayout.PropertyField(_heldItemTiming);
            EditorGUILayout.PropertyField(_consumesHeldItem);
        }
        EditorGUILayout.EndVertical();

        serializedObject.ApplyModifiedProperties();
    }
}