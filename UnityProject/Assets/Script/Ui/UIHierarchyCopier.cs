using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using System.Text;
using TMPro;
using UnityEngine.UI;

#if UNITY_EDITOR
using UnityEditor;
#endif

public class DemoUITest : MonoBehaviour
{
    [Header("UI References (auto-created if null)")]
    [SerializeField] private Canvas targetCanvas;
    [SerializeField] private TMP_Text outputText;

    private bool onlySelected = true;
    private bool includeTag = true;
    private bool includeLayer = true;
    private bool includeActive = true;
    private bool includeComponentList = true;
    private bool includeComponentProperties = true;

    private ScrollRect scrollRect;
    private RectTransform contentRect;

    private void Start()
    {
        if (FindAnyObjectByType<EventSystem>() == null)
        {
            GameObject eventSystemGO = new GameObject("EventSystem");
            eventSystemGO.AddComponent<EventSystem>();

            System.Type inputModuleType = System.Type.GetType("UnityEngine.InputSystem.UI.InputSystemUIInputModule, Unity.InputSystem");
            if (inputModuleType != null)
                eventSystemGO.AddComponent(inputModuleType);
            else
                eventSystemGO.AddComponent<StandaloneInputModule>();
        }

        if (targetCanvas == null)
            CreateUICanvas();

        BuildUI();
    }

    #region UI Construction
    private void CreateUICanvas()
    {
        GameObject canvasGO = new GameObject("DemoTestCanvas");
        targetCanvas = canvasGO.AddComponent<Canvas>();
        targetCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
        CanvasScaler scaler = canvasGO.AddComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);
        scaler.matchWidthOrHeight = 0.5f;
        canvasGO.AddComponent<GraphicRaycaster>();
        canvasGO.transform.SetParent(transform);
    }

    private void BuildUI()
    {
        // Panel – nearly full screen (96% width/height)
        GameObject panelGO = new GameObject("Panel");
        panelGO.transform.SetParent(targetCanvas.transform, false);
        RectTransform panelRect = panelGO.AddComponent<RectTransform>();
        panelRect.anchorMin = new Vector2(0.02f, 0.02f);
        panelRect.anchorMax = new Vector2(0.98f, 0.98f);
        panelRect.offsetMin = Vector2.zero;
        panelRect.offsetMax = Vector2.zero;

        Image panelImage = panelGO.AddComponent<Image>();
        panelImage.color = new Color(0.1f, 0.1f, 0.15f, 0.95f);

        VerticalLayoutGroup layout = panelGO.AddComponent<VerticalLayoutGroup>();
        layout.padding = new RectOffset(30, 30, 30, 30);
        layout.spacing = 15;
        layout.childAlignment = TextAnchor.UpperLeft;
        layout.childForceExpandWidth = true;
        layout.childForceExpandHeight = false;

        // Title – huge
        CreateLabel(panelGO, "Hierarchy Exporter - Demo Test", 48, FontStyles.Bold);

        // Options grid
        GameObject optionsGroup = new GameObject("OptionsGroup");
        optionsGroup.transform.SetParent(panelGO.transform, false);
        HorizontalLayoutGroup hLayout = optionsGroup.AddComponent<HorizontalLayoutGroup>();
        hLayout.childForceExpandWidth = true;
        hLayout.spacing = 30;

        GameObject colLeft = new GameObject("ColLeft");
        colLeft.transform.SetParent(optionsGroup.transform, false);
        VerticalLayoutGroup vLeft = colLeft.AddComponent<VerticalLayoutGroup>();
        vLeft.childAlignment = TextAnchor.UpperLeft;
        vLeft.childForceExpandWidth = true;
        vLeft.spacing = 12;

        GameObject colRight = new GameObject("ColRight");
        colRight.transform.SetParent(optionsGroup.transform, false);
        VerticalLayoutGroup vRight = colRight.AddComponent<VerticalLayoutGroup>();
        vRight.childAlignment = TextAnchor.UpperLeft;
        vRight.childForceExpandWidth = true;
        vRight.spacing = 12;

        onlySelected = CreateToggle(colLeft, "Selected only", true);
        includeTag = CreateToggle(colLeft, "Include Tag", true);
        includeLayer = CreateToggle(colLeft, "Include Layer", true);
        includeActive = CreateToggle(colRight, "Include Active State", true);
        includeComponentList = CreateToggle(colRight, "Include Component List", true);
        includeComponentProperties = CreateToggle(colRight, "Include Component Properties", true);

        // Export Button
        GameObject btnGO = new GameObject("ExportButton");
        btnGO.transform.SetParent(panelGO.transform, false);
        Button btn = btnGO.AddComponent<Button>();
        btn.targetGraphic = btnGO.AddComponent<Image>();
        btn.targetGraphic.color = new Color(0.2f, 0.6f, 0.9f);

        LayoutElement btnLayout = btnGO.AddComponent<LayoutElement>();
        btnLayout.minHeight = 70;
        btnLayout.flexibleWidth = 1;

        GameObject btnTextGO = new GameObject("Text");
        btnTextGO.transform.SetParent(btnGO.transform, false);
        TextMeshProUGUI btnText = btnTextGO.AddComponent<TextMeshProUGUI>();
        btnText.text = "▶ EXPORT & SHOW";
        btnText.fontSize = 36;
        btnText.fontStyle = FontStyles.Bold;
        btnText.color = Color.white;
        btnText.alignment = TextAlignmentOptions.Center;
        btnText.enableAutoSizing = false;

        RectTransform btnTextRect = btnTextGO.GetComponent<RectTransform>();
        btnTextRect.anchorMin = Vector2.zero;
        btnTextRect.anchorMax = Vector2.one;
        btnTextRect.offsetMin = Vector2.zero;
        btnTextRect.offsetMax = Vector2.zero;

        btn.onClick.AddListener(OnExportClicked);

        // ---- ScrollView with Scrollbar ----
        GameObject scrollContainer = new GameObject("ScrollView");
        scrollContainer.transform.SetParent(panelGO.transform, false);
        RectTransform scrollContainerRect = scrollContainer.AddComponent<RectTransform>();
        scrollContainerRect.anchorMin = Vector2.zero;
        scrollContainerRect.anchorMax = Vector2.one;
        LayoutElement scrollContainerLayout = scrollContainer.AddComponent<LayoutElement>();
        scrollContainerLayout.flexibleHeight = 1;

        // Viewport
        GameObject viewportGO = new GameObject("Viewport");
        viewportGO.transform.SetParent(scrollContainer.transform, false);
        RectTransform viewportRect = viewportGO.AddComponent<RectTransform>();
        viewportRect.anchorMin = new Vector2(0, 0);
        viewportRect.anchorMax = new Vector2(0.9f, 1);
        viewportRect.offsetMin = Vector2.zero;
        viewportRect.offsetMax = Vector2.zero;
        viewportGO.AddComponent<Image>().color = new Color(0.05f, 0.05f, 0.08f);
        viewportGO.AddComponent<Mask>().showMaskGraphic = true;

        // Content
        GameObject contentGO = new GameObject("Content");
        contentGO.transform.SetParent(viewportGO.transform, false);
        contentRect = contentGO.AddComponent<RectTransform>();
        contentRect.anchorMin = new Vector2(0, 1);
        contentRect.anchorMax = new Vector2(1, 1);
        contentRect.pivot = new Vector2(0.5f, 1);
        contentRect.sizeDelta = new Vector2(0, 0);

        // Output Text – bigger font
        GameObject outputTextGO = new GameObject("OutputText");
        outputTextGO.transform.SetParent(contentGO.transform, false);
        outputText = outputTextGO.AddComponent<TextMeshProUGUI>();
        outputText.fontSize = 28;
        outputText.color = new Color(0.9f, 0.95f, 1f);
        outputText.enableAutoSizing = false;
        outputText.alignment = TextAlignmentOptions.TopLeft;
        outputText.overflowMode = TextOverflowModes.Overflow;

        RectTransform outputRect = outputText.rectTransform;
        outputRect.anchorMin = new Vector2(0, 1);
        outputRect.anchorMax = new Vector2(1, 1);
        outputRect.pivot = new Vector2(0.5f, 1);
        outputRect.sizeDelta = new Vector2(0, 0);

        outputText.text = "⏳ Prêt à exporter...\nSélectionnez un objet dans la Hiérarchie et cliquez sur 'Export & Show'.";

        // Scrollbar
        GameObject scrollbarGO = new GameObject("Scrollbar Vertical");
        scrollbarGO.transform.SetParent(scrollContainer.transform, false);
        RectTransform scrollbarRect = scrollbarGO.AddComponent<RectTransform>();
        scrollbarRect.anchorMin = new Vector2(0.9f, 0);
        scrollbarRect.anchorMax = new Vector2(1, 1);
        scrollbarRect.offsetMin = new Vector2(8, 0);
        scrollbarRect.offsetMax = new Vector2(0, 0);

        Scrollbar scrollbar = scrollbarGO.AddComponent<Scrollbar>();
        scrollbar.direction = Scrollbar.Direction.BottomToTop;

        GameObject slidingArea = new GameObject("Sliding Area");
        slidingArea.transform.SetParent(scrollbarGO.transform, false);
        RectTransform slidingRect = slidingArea.AddComponent<RectTransform>();
        slidingRect.anchorMin = Vector2.zero;
        slidingRect.anchorMax = Vector2.one;
        slidingRect.offsetMin = new Vector2(0, 15);
        slidingRect.offsetMax = new Vector2(0, -15);

        GameObject handleGO = new GameObject("Handle");
        handleGO.transform.SetParent(slidingArea.transform, false);
        RectTransform handleRect = handleGO.AddComponent<RectTransform>();
        handleRect.anchorMin = new Vector2(0, 0);
        handleRect.anchorMax = new Vector2(1, 0);
        handleRect.sizeDelta = new Vector2(0, 30);
        handleGO.AddComponent<Image>().color = new Color(0.3f, 0.3f, 0.4f);

        scrollbar.handleRect = handleRect;
        scrollbar.targetGraphic = handleGO.GetComponent<Image>();

        scrollRect = scrollContainer.AddComponent<ScrollRect>();
        scrollRect.horizontal = false;
        scrollRect.vertical = true;
        scrollRect.viewport = viewportRect;
        scrollRect.content = contentRect;
        scrollRect.verticalScrollbar = scrollbar;
        scrollRect.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;

        Canvas.ForceUpdateCanvases();
        UpdateContentHeight();
    }

    private void UpdateContentHeight()
    {
        float textHeight = outputText.preferredHeight;
        contentRect.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, textHeight);
    }

    private void CreateLabel(GameObject parent, string text, int fontSize, FontStyles style)
    {
        GameObject labelGO = new GameObject("Label_" + text.Replace(" ", ""));
        labelGO.transform.SetParent(parent.transform, false);
        TextMeshProUGUI label = labelGO.AddComponent<TextMeshProUGUI>();
        label.text = text;
        label.fontSize = fontSize;
        label.fontStyle = style;
        label.color = Color.white;
        label.alignment = TextAlignmentOptions.Left;
        label.enableAutoSizing = false;
        LayoutElement layout = labelGO.AddComponent<LayoutElement>();
        layout.minHeight = 60;
        layout.flexibleWidth = 1;
    }

    private bool CreateToggle(GameObject parent, string labelText, bool defaultValue)
    {
        GameObject toggleGO = new GameObject("Toggle_" + labelText.Replace(" ", ""));
        toggleGO.transform.SetParent(parent.transform, false);
        Toggle toggle = toggleGO.AddComponent<Toggle>();
        toggle.isOn = defaultValue;

        Image bgImage = toggleGO.AddComponent<Image>();
        bgImage.color = new Color(0.2f, 0.2f, 0.25f);

        GameObject checkGO = new GameObject("Checkmark");
        checkGO.transform.SetParent(toggleGO.transform, false);
        Image checkImage = checkGO.AddComponent<Image>();
        checkImage.color = new Color(0f, 0.8f, 0.4f);
        checkImage.rectTransform.anchorMin = new Vector2(0.1f, 0.1f);
        checkImage.rectTransform.anchorMax = new Vector2(0.9f, 0.9f);
        checkImage.rectTransform.offsetMin = Vector2.zero;
        checkImage.rectTransform.offsetMax = Vector2.zero;
        toggle.graphic = checkImage;

        GameObject txtGO = new GameObject("Label");
        txtGO.transform.SetParent(toggleGO.transform, false);
        TextMeshProUGUI txt = txtGO.AddComponent<TextMeshProUGUI>();
        txt.text = labelText;
        txt.fontSize = 30;
        txt.color = Color.white;
        txt.alignment = TextAlignmentOptions.Left;
        txt.enableAutoSizing = false;

        RectTransform txtRect = txtGO.GetComponent<RectTransform>();
        txtRect.anchorMin = new Vector2(0.3f, 0);
        txtRect.anchorMax = new Vector2(1, 1);
        txtRect.offsetMin = Vector2.zero;
        txtRect.offsetMax = Vector2.zero;

        LayoutElement layout = toggleGO.AddComponent<LayoutElement>();
        layout.minHeight = 50;
        layout.flexibleWidth = 1;

        toggle.onValueChanged.AddListener((val) =>
        {
            if (labelText == "Selected only") onlySelected = val;
            else if (labelText == "Include Tag") includeTag = val;
            else if (labelText == "Include Layer") includeLayer = val;
            else if (labelText == "Include Active State") includeActive = val;
            else if (labelText == "Include Component List") includeComponentList = val;
            else if (labelText == "Include Component Properties") includeComponentProperties = val;
        });

        return toggle.isOn;
    }
    #endregion

    #region Export Logic
    #if UNITY_EDITOR
    private static string GetPropValueString(SerializedProperty prop)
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
        catch (System.Exception e) { return $"<error: {e.Message}>"; }
    }
    #endif

    private void OnExportClicked()
    {
        #if !UNITY_EDITOR
        outputText.text = "⚠️ Ce démo ne fonctionne que dans l'Éditeur Unity.";
        return;
        #endif

        if (onlySelected && Selection.activeGameObject == null)
        {
            outputText.text = "⚠️ ERREUR : Aucun GameObject sélectionné.\n<color=yellow>👉 Sélectionnez un objet dans la Hiérarchie.</color>";
            UpdateContentHeight();
            return;
        }

        StringBuilder sb = new StringBuilder();

        #if UNITY_EDITOR
        if (onlySelected)
            AppendCustom(Selection.activeGameObject.transform, "", sb);
        else
        {
            var roots = SceneManager.GetActiveScene().GetRootGameObjects();
            if (roots.Length == 0)
            {
                outputText.text = "⚠️ La scène ne contient aucun GameObject racine.";
                UpdateContentHeight();
                return;
            }
            foreach (var root in roots)
                AppendCustom(root.transform, "", sb);
        }
        #endif

        string exported = sb.ToString();

        if (string.IsNullOrWhiteSpace(exported))
            outputText.text = "⚠️ L'export est vide.\n<color=yellow>Vérifiez les options et la sélection.</color>";
        else
        {
            exported += "\n\n<color=green>✅ Copied to clipboard!</color>";
            outputText.text = exported;
        }

        Canvas.ForceUpdateCanvases();
        UpdateContentHeight();

        #if UNITY_EDITOR
        GUIUtility.systemCopyBuffer = exported;
        Debug.Log($"Export terminé ({exported.Length} caractères).");
        #endif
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
            #if UNITY_EDITOR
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
                    sb.Append($"\n{indent}      {prop.displayName}: {GetPropValueString(prop)}");
                }
            }
            #else
            sb.Append($"\n{indent}    (Propriétés disponibles uniquement dans l'Éditeur)");
            #endif
        }

        sb.AppendLine();
        foreach (Transform child in t)
            AppendCustom(child, indent + "  ", sb);
    }
    #endregion
}