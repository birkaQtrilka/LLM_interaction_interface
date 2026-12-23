using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

public class ChatManager : MonoBehaviour
{
    [SerializeField] ChatMessage messagePrefab;
    [SerializeField] Transform chatContent;
    [SerializeField] ScrollRect scrollRect;

    [Header("Input Focus")]
    // When false, pressing Enter unfocuses the input so WASD moves the camera again.
    // When true, restores the old behavior of keeping the chat input focused after submit.
    [SerializeField] bool keepFocusAfterSubmit = false;

    [Header("Visibility Toggle")]
    [SerializeField] Key toggleVisibilityKey = Key.Q;
    [SerializeField] GameObject[] chatElements;
    [SerializeField] UnityEngine.UI.Button showChatButton;
    [SerializeField] TextMeshProUGUI unreadCountText;
    [SerializeField] UnityEngine.UI.Image unreadBadgeImage;
    [SerializeField] Color unreadBadgeColor = new Color(0.29f, 0.56f, 0.95f, 1f);
    [SerializeField] Color noUnreadBadgeColor = new Color(0.22f, 0.25f, 0.30f, 0.9f);

    public string[] preparedMessages;
    // A pause shorter than this still counts as typing, like a short pause in speech
    [SerializeField] float typingGraceSeconds = 2f;

    TMP_InputField input;
    UnityEngine.UI.Button inputBtn;
    float lastKeyTime = float.NegativeInfinity;
    bool isHidden;
    int unreadCount;

    public UnityEvent<string> OnTextSent;
    public bool CanSend => input != null && input.interactable;
    public bool IsInputFocused => input != null && input.isFocused;
    public bool IsHidden => isHidden;
    // The player is writing a message. Typing stands in for speaking, so NPCs treat it as the player talking
    // Empty text is not typing, so sending or clearing the field ends it at once
    public bool IsTyping => input != null && input.interactable && input.text.Length > 0 && Time.time - lastKeyTime < typingGraceSeconds;

    private void Awake()
    {
        input = GetComponentInChildren<TMP_InputField>(true);
        if (input != null)
        {
            input.onSubmit.AddListener(OnSubmit);
            input.onValueChanged.AddListener(_ => lastKeyTime = Time.time);
        }

        // Button OnClick is empty in the scene; Enter alone is easy to miss in Game view
        UnityEngine.UI.Button[] buttons = GetComponentsInChildren<UnityEngine.UI.Button>(true);
        foreach (UnityEngine.UI.Button btn in buttons)
        {
            if (btn == showChatButton) continue;
            inputBtn = btn;
            break;
        }
        if (inputBtn != null && input != null)
        {
            inputBtn.onClick.AddListener(() => OnSubmit(input.text));
        }

        if (showChatButton != null)
        {
            showChatButton.onClick.AddListener(() => SetChatHidden(false));
        }

        ApplyVisibilityState();
    }

    private void Update()
    {
        Keyboard keyboard = Keyboard.current;
        if (keyboard == null || toggleVisibilityKey == Key.None) return;

        if (!keyboard[toggleVisibilityKey].wasPressedThisFrame) return;
        if (IsInputFocused || IsAnyOtherTextInputFocused()) return;

        SetChatHidden(!isHidden);
    }

    public void SetActiveSending(bool isActive)
    {
        if (input != null) input.interactable = isActive;
        if (inputBtn != null) inputBtn.interactable = isActive;
        // Disabling the field drops focus, so only give it back when keeping focus is enabled and chat is visible
        if (isActive && keepFocusAfterSubmit && !isHidden && input != null)
        {
            input.ActivateInputField();
        }
    }

    public void SetChatHidden(bool hidden)
    {
        if (isHidden == hidden) return;

        isHidden = hidden;
        if (hidden)
        {
            unreadCount = 0;
            UnfocusInput();
        }
        else
        {
            unreadCount = 0;
            EventSystem eventSystem = EventSystem.current;
            if (eventSystem != null && showChatButton != null && eventSystem.currentSelectedGameObject == showChatButton.gameObject)
            {
                eventSystem.SetSelectedGameObject(null);
            }
        }

        ApplyVisibilityState();

        if (!hidden)
        {
            ScrollToBottom();
        }
    }

    private void ApplyVisibilityState()
    {
        if (chatElements != null)
        {
            foreach (GameObject element in chatElements)
            {
                if (element != null) element.SetActive(!isHidden);
            }
        }

        if (showChatButton != null)
        {
            showChatButton.gameObject.SetActive(isHidden);
        }

        UpdateUnreadDisplay();
    }

    private void UpdateUnreadDisplay()
    {
        if (unreadCountText != null)
        {
            unreadCountText.text = unreadCount.ToString();
        }

        if (unreadBadgeImage != null)
        {
            unreadBadgeImage.color = unreadCount > 0 ? unreadBadgeColor : noUnreadBadgeColor;
        }
    }

    private void UnfocusInput()
    {
        if (input == null) return;
        input.DeactivateInputField();

        EventSystem eventSystem = EventSystem.current;
        if (eventSystem != null && eventSystem.currentSelectedGameObject == input.gameObject)
        {
            eventSystem.SetSelectedGameObject(null);
        }
    }

    private void ApplyPostSubmitFocus()
    {
        if (keepFocusAfterSubmit && !isHidden && input != null)
        {
            // Enter deselects the field by default; reselect so the next message can be typed right away
            input.ActivateInputField();
        }
        else
        {
            UnfocusInput();
        }
    }

    private void OnSubmit(string txt)
    {
        if (string.IsNullOrWhiteSpace(txt) || !CanSend) return;

        LookCast look = Camera.main != null ? Camera.main.GetComponent<LookCast>() : null;
        NPC nurse = null;
        if (look != null && !look.TryChoose(txt, out nurse, out string reason))
        {
            AddChat("System: " + reason);
            ApplyPostSubmitFocus();
            return;
        }

        AddChat(nurse != null ? "to " + nurse.name + ": " + txt : "You: " + txt);
        input.text = string.Empty;
        ApplyPostSubmitFocus();

        OnTextSent?.Invoke(txt);
    }

    // Returns the message so a caller can keep updating it, like DialoguePlayer typing a line
    public ChatMessage AddChat(string txt)
    {
        ChatMessage message = Instantiate(messagePrefab, chatContent);
        message.SetText(txt);

        if (isHidden)
        {
            unreadCount++;
            UpdateUnreadDisplay();
        }
        else
        {
            ScrollToBottom();
        }

        return message;
    }

    public void ScrollToBottom()
    {
        // Forces Unity to instantly recalculate UI layout sizes (like Content Size Fitter)
        Canvas.ForceUpdateCanvases();

        if (scrollRect != null)
        {
            scrollRect.verticalNormalizedPosition = 0f;
        }
    }

    static bool IsAnyOtherTextInputFocused()
    {
        EventSystem eventSystem = EventSystem.current;
        if (eventSystem == null || eventSystem.currentSelectedGameObject == null) return false;

        GameObject selected = eventSystem.currentSelectedGameObject;
        if (selected.TryGetComponent(out TMP_InputField tmpInput) && tmpInput.isFocused)
            return true;
        if (selected.TryGetComponent(out InputField legacyInput) && legacyInput.isFocused)
            return true;

        return false;
    }
}