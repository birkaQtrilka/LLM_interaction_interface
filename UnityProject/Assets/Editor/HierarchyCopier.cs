using UnityEngine;
using UnityEditor;
using UnityEngine.SceneManagement;
using System.Text;

namespace Fezodblue.HierarchyTextCopier
{
    public static class HierarchyTextExporter
    {
        [MenuItem("Tools/Copy Hierarchy as Text/Quick: Names only", false, 0)]
        private static void QuickNames() => Copy(DetailLevel.Names);
        [MenuItem("Tools/Copy Hierarchy as Text/Quick: Names only", true)]
        private static bool ValidateQuickNames() => Selection.activeGameObject != null;

        [MenuItem("Tools/Copy Hierarchy as Text/Quick: Basic info", false, 1)]
        private static void QuickBasic() => Copy(DetailLevel.BasicInfo);
        [MenuItem("Tools/Copy Hierarchy as Text/Quick: Basic info", true)]
        private static bool ValidateQuickBasic() => Selection.activeGameObject != null;

        [MenuItem("Tools/Copy Hierarchy as Text/Quick: Component list", false, 2)]
        private static void QuickComponents() => Copy(DetailLevel.ComponentList);
        [MenuItem("Tools/Copy Hierarchy as Text/Quick: Component list", true)]
        private static bool ValidateQuickComponents() => Selection.activeGameObject != null;

        [MenuItem("Tools/Copy Hierarchy as Text/Quick: Full properties", false, 3)]
        private static void QuickFull() => Copy(DetailLevel.FullProperties);
        [MenuItem("Tools/Copy Hierarchy as Text/Quick: Full properties", true)]
        private static bool ValidateQuickFull() => Selection.activeGameObject != null;

        [MenuItem("Tools/Copy Hierarchy as Text/Open Export Window", false, 50)]
        private static void OpenWindow() => EditorWindow.GetWindow<HierarchyExportWindow>("Hierarchy Export");

        public enum DetailLevel { Names, BasicInfo, ComponentList, FullProperties }

        private static void Copy(DetailLevel level)
        {
            if (Selection.activeGameObject == null)
            {
                Debug.LogWarning("Select a GameObject first.");
                return;
            }
            Export(true, level);
        }

        public static void Export(bool onlySelected, DetailLevel level)
        {
            StringBuilder sb = new StringBuilder();
            if (onlySelected)
            {
                if (Selection.activeGameObject == null)
                {
                    Debug.LogWarning("No GameObject selected.");
                    return;
                }
                AppendGameObject(Selection.activeGameObject.transform, "", sb, level);
            }
            else
            {
                foreach (var root in SceneManager.GetActiveScene().GetRootGameObjects())
                    AppendGameObject(root.transform, "", sb, level);
            }

            string result = sb.ToString();
            GUIUtility.systemCopyBuffer = result;
            Debug.Log($"Hierarchy copied ({level}) – {result.Length} characters.");
        }

        private static void AppendGameObject(Transform t, string indent, StringBuilder sb, DetailLevel level)
        {
            sb.Append(indent);
            sb.Append("- ");
            sb.Append(t.name);

            if (level >= DetailLevel.BasicInfo)
            {
                sb.Append($" [Tag: {t.tag}, Layer: {LayerMask.LayerToName(t.gameObject.layer)}, Active: {t.gameObject.activeSelf}]");
            }

            if (level >= DetailLevel.ComponentList)
            {
                Component[] components = t.GetComponents<Component>();
                sb.Append("\n" + indent + "  Components: ");
                sb.Append(string.Join(", ", System.Array.ConvertAll(components, c => c == null ? "Missing" : c.GetType().Name)));
            }

            if (level >= DetailLevel.FullProperties)
            {
                sb.Append("\n" + indent + "  Properties:");
                foreach (Component comp in t.GetComponents<Component>())
                {
                    if (comp == null) continue;
                    SerializedObject so = new SerializedObject(comp);
                    SerializedProperty prop = so.GetIterator();
                    bool first = true;
                    while (prop.NextVisible(true))
                    {
                        if (prop.name == "m_Script") continue;
                        if (first)
                        {
                            sb.Append($"\n{indent}    [{comp.GetType().Name}]");
                            first = false;
                        }
                        sb.Append($"\n{indent}      {prop.displayName}: {GetPropertyValueString(prop)}");
                    }
                }
            }

            sb.AppendLine();
            foreach (Transform child in t)
                AppendGameObject(child, indent + "  ", sb, level);
        }

        public static string GetPropertyValueString(SerializedProperty prop)
        {
            try
            {
                switch (prop.propertyType)
                {
                    case SerializedPropertyType.Integer: return prop.intValue.ToString();
                    case SerializedPropertyType.Boolean: return prop.boolValue.ToString();
                    case SerializedPropertyType.Float: return prop.floatValue.ToString("G");
                    case SerializedPropertyType.String: return "\"" + prop.stringValue + "\"";
                    case SerializedPropertyType.Color: return prop.colorValue.ToString();
                    case SerializedPropertyType.ObjectReference:
                        return prop.objectReferenceValue ? prop.objectReferenceValue.name : "null";
                    case SerializedPropertyType.Enum:
                        int idx = prop.enumValueIndex;
                        if (idx >= 0 && idx < prop.enumDisplayNames.Length)
                            return prop.enumDisplayNames[idx];
                        return "Unknown";
                    case SerializedPropertyType.Vector2: return prop.vector2Value.ToString();
                    case SerializedPropertyType.Vector3: return prop.vector3Value.ToString();
                    case SerializedPropertyType.Vector4: return prop.vector4Value.ToString();
                    case SerializedPropertyType.Rect: return prop.rectValue.ToString();
                    case SerializedPropertyType.ArraySize: return $"size {prop.intValue}";
                    case SerializedPropertyType.AnimationCurve: return prop.animationCurveValue.ToString();
                    case SerializedPropertyType.Bounds: return prop.boundsValue.ToString();
                    case SerializedPropertyType.Gradient: return "Gradient (not shown)";
                    case SerializedPropertyType.Quaternion: return prop.quaternionValue.ToString();
                    case SerializedPropertyType.ExposedReference:
                        return prop.exposedReferenceValue ? prop.exposedReferenceValue.name : "null";
                    case SerializedPropertyType.Vector2Int: return prop.vector2IntValue.ToString();
                    case SerializedPropertyType.Vector3Int: return prop.vector3IntValue.ToString();
                    case SerializedPropertyType.RectInt: return prop.rectIntValue.ToString();
                    case SerializedPropertyType.BoundsInt: return prop.boundsIntValue.ToString();
                    default: return "(unsupported type)";
                }
            }
            catch (System.Exception e)
            {
                return $"<error: {e.Message}>";
            }
        }
    }

    public class HierarchyExportWindow : EditorWindow
    {
        private bool onlySelected = true;
        private bool includeTag = true;
        private bool includeLayer = true;
        private bool includeActive = true;
        private bool includeComponentList = true;
        private bool includeComponentProperties = true;

        private void OnGUI()
        {
            GUILayout.Label("Export Options", EditorStyles.boldLabel);

            onlySelected = EditorGUILayout.Toggle("Selected only", onlySelected);
            EditorGUILayout.Space(5);

            includeTag = EditorGUILayout.Toggle("Include Tag", includeTag);
            includeLayer = EditorGUILayout.Toggle("Include Layer", includeLayer);
            includeActive = EditorGUILayout.Toggle("Include Active State", includeActive);
            includeComponentList = EditorGUILayout.Toggle("Include Component List", includeComponentList);
            includeComponentProperties = EditorGUILayout.Toggle("Include Component Properties", includeComponentProperties);

            EditorGUILayout.Space(10);

            if (GUILayout.Button("Copy to Clipboard", GUILayout.Height(30)))
            {
                ExportWithToggles();
            }
        }

        private void ExportWithToggles()
        {
            if (onlySelected && Selection.activeGameObject == null)
            {
                Debug.LogWarning("No GameObject selected.");
                return;
            }

            StringBuilder sb = new StringBuilder();
            if (onlySelected)
            {
                AppendCustom(Selection.activeGameObject.transform, "", sb);
            }
            else
            {
                foreach (var root in SceneManager.GetActiveScene().GetRootGameObjects())
                    AppendCustom(root.transform, "", sb);
            }

            string result = sb.ToString();
            GUIUtility.systemCopyBuffer = result;
            Debug.Log($"Custom hierarchy copied – {result.Length} characters.");
        }

        private void AppendCustom(Transform t, string indent, StringBuilder sb)
        {
            sb.Append(indent);
            sb.Append("- ");
            sb.Append(t.name);

            if (includeTag || includeLayer || includeActive)
            {
                sb.Append(" [");
                bool first = true;
                if (includeTag) { sb.Append("Tag: " + t.tag); first = false; }
                if (includeLayer) { if (!first) sb.Append(", "); sb.Append("Layer: " + LayerMask.LayerToName(t.gameObject.layer)); first = false; }
                if (includeActive) { if (!first) sb.Append(", "); sb.Append("Active: " + t.gameObject.activeSelf); }
                sb.Append("]");
            }

            if (includeComponentList)
            {
                Component[] comps = t.GetComponents<Component>();
                sb.Append("\n" + indent + "  Components: ");
                sb.Append(string.Join(", ", System.Array.ConvertAll(comps, c => c == null ? "Missing" : c.GetType().Name)));
            }

            if (includeComponentProperties)
            {
                sb.Append("\n" + indent + "  Properties:");
                foreach (Component comp in t.GetComponents<Component>())
                {
                    if (comp == null) continue;
                    SerializedObject so = new SerializedObject(comp);
                    SerializedProperty prop = so.GetIterator();
                    bool first = true;
                    while (prop.NextVisible(true))
                    {
                        if (prop.name == "m_Script") continue;
                        if (first)
                        {
                            sb.Append($"\n{indent}    [{comp.GetType().Name}]");
                            first = false;
                        }
                        sb.Append($"\n{indent}      {prop.displayName}: {HierarchyTextExporter.GetPropertyValueString(prop)}");
                    }
                }
            }

            sb.AppendLine();
            foreach (Transform child in t)
                AppendCustom(child, indent + "  ", sb);
        }
    }
}