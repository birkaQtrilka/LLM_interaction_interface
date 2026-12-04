#if UNITY_EDITOR
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

public class UnrealAdditiveFixWindow : EditorWindow
{
    [SerializeField] List<Object> models = new List<Object>();
    [SerializeField] Animator referenceRig;
    [SerializeField] Vector3 counterRotation = new Vector3(-90f, 0f, 0f);
    [SerializeField] bool clearRootNode = true;
    [SerializeField] bool bakeRootIntoPose = true;
    Vector2 scroll;

    [MenuItem("Tools/Animation/Unreal Additive Fix")]
    static void Open() => GetWindow<UnrealAdditiveFixWindow>("Unreal Additive Fix");

    void OnGUI()
    {
        EditorGUILayout.HelpBox(
            "For Unreal (Z-up) FBX animations played on an additive Animator layer. " +
            "Marked models get their position offsets rotated on import so the layer does not lift the character, " +
            "and their additive reference pose is set to the first frame. Marked clips look wrong on an Override layer.",
            MessageType.Info);

        EditorGUILayout.Space();
        EditorGUILayout.LabelField("Settings", EditorStyles.boldLabel);
        referenceRig = (Animator)EditorGUILayout.ObjectField(
            new GUIContent("Reference rig", "Animator that plays these clips. Its local rotation is used as the counter-rotation."),
            referenceRig, typeof(Animator), true);
        using (new EditorGUI.DisabledScope(referenceRig != null))
            counterRotation = EditorGUILayout.Vector3Field("Counter-rotation", referenceRig != null ? referenceRig.transform.localEulerAngles : counterRotation);
        clearRootNode = EditorGUILayout.Toggle(new GUIContent("Clear root node", "Stops the pelvis from being used as a root motion node."), clearRootNode);
        bakeRootIntoPose = EditorGUILayout.Toggle(new GUIContent("Bake root into pose", "Keeps any root motion on the bones instead of moving the character."), bakeRootIntoPose);

        EditorGUILayout.Space();
        EditorGUILayout.LabelField("Models", EditorStyles.boldLabel);
        DrawDropArea();
        using (new EditorGUILayout.HorizontalScope())
        {
            if (GUILayout.Button("Add selected")) AddSelected();
            if (GUILayout.Button("Find marked")) FindMarked();
            if (GUILayout.Button("Clear list")) models.Clear();
        }

        scroll = EditorGUILayout.BeginScrollView(scroll);
        for (int i = 0; i < models.Count; i++)
        {
            using (new EditorGUILayout.HorizontalScope())
            {
                models[i] = EditorGUILayout.ObjectField(models[i], typeof(Object), false);
                var importer = Importer(models[i]);
                string status = importer == null ? "not a model" : UnrealAdditiveFixPostprocessor.IsMarked(importer) ? "fixed" : "not fixed";
                GUILayout.Label(status, GUILayout.Width(70));
                if (GUILayout.Button("X", GUILayout.Width(22)))
                {
                    models.RemoveAt(i);
                    GUIUtility.ExitGUI();
                }
            }
        }
        EditorGUILayout.EndScrollView();

        EditorGUILayout.Space();
        using (new EditorGUI.DisabledScope(models.Count == 0))
        using (new EditorGUILayout.HorizontalScope())
        {
            if (GUILayout.Button("Apply fix and reimport", GUILayout.Height(28))) Apply(true);
            if (GUILayout.Button("Remove fix and reimport", GUILayout.Height(28))) Apply(false);
        }
    }

    void DrawDropArea()
    {
        var rect = GUILayoutUtility.GetRect(0f, 40f, GUILayout.ExpandWidth(true));
        GUI.Box(rect, "Drop FBX files or folders here", EditorStyles.helpBox);
        var e = Event.current;
        if (!rect.Contains(e.mousePosition) || (e.type != EventType.DragUpdated && e.type != EventType.DragPerform)) return;
        DragAndDrop.visualMode = DragAndDropVisualMode.Copy;
        if (e.type == EventType.DragPerform)
        {
            DragAndDrop.AcceptDrag();
            foreach (var path in DragAndDrop.paths) AddPath(path);
        }
        e.Use();
    }

    void AddSelected()
    {
        foreach (var guid in Selection.assetGUIDs)
            AddPath(AssetDatabase.GUIDToAssetPath(guid));
    }

    void AddPath(string path)
    {
        if (AssetDatabase.IsValidFolder(path))
        {
            foreach (var guid in AssetDatabase.FindAssets("t:Model", new[] { path }))
                AddPath(AssetDatabase.GUIDToAssetPath(guid));
            return;
        }
        if (!(AssetImporter.GetAtPath(path) is ModelImporter)) return;
        var asset = AssetDatabase.LoadMainAssetAtPath(path);
        if (asset != null && !models.Contains(asset)) models.Add(asset);
    }

    void FindMarked()
    {
        foreach (var guid in AssetDatabase.FindAssets("t:Model", new[] { "Assets" }))
        {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            if (UnrealAdditiveFixPostprocessor.IsMarked(AssetImporter.GetAtPath(path))) AddPath(path);
        }
    }

    static ModelImporter Importer(Object asset) =>
        asset == null ? null : AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(asset)) as ModelImporter;

    void Apply(bool enable)
    {
        var euler = referenceRig != null ? referenceRig.transform.localEulerAngles : counterRotation;
        try
        {
            AssetDatabase.StartAssetEditing();
            foreach (var model in models)
            {
                var importer = Importer(model);
                if (importer == null) continue;
                UnrealAdditiveFixPostprocessor.SetMarker(importer, enable, euler);
                if (enable) ConfigureClips(importer);
                importer.SaveAndReimport();
            }
        }
        finally
        {
            AssetDatabase.StopAssetEditing();
        }
    }

    void ConfigureClips(ModelImporter importer)
    {
        if (clearRootNode) importer.motionNodeName = "";
        var clips = importer.clipAnimations;
        if (clips == null || clips.Length == 0) clips = importer.defaultClipAnimations;
        foreach (var clip in clips)
        {
            clip.hasAdditiveReferencePose = true;
            clip.additiveReferencePoseFrame = clip.firstFrame;
            if (bakeRootIntoPose)
            {
                clip.lockRootRotation = true;
                clip.lockRootHeightY = true;
                clip.lockRootPositionXZ = true;
                clip.keepOriginalOrientation = true;
                clip.keepOriginalPositionY = true;
                clip.keepOriginalPositionXZ = true;
            }
        }
        importer.clipAnimations = clips;
    }
}
#endif
