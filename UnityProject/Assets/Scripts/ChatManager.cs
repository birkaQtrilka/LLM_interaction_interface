using TMPro;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

public class ChatManager : MonoBehaviour
{
    [SerializeField] ChatMessage messagePrefab;
    [SerializeField] Transform chatContent;
    [SerializeField] ScrollRect scrollRect;

    public string[] preparedMessages;
    // A pause shorter than this still counts as typing, like a short pause in speech
    [SerializeField] float typingGraceSeconds = 2f;

    TMP_InputField input;
    Button inputBtn;
    float lastKeyTime = float.NegativeInfinity;

    public UnityEvent<string> OnTextSent;
    public bool CanSend => input.interactable;
    // The player is writing a message. Typing stands in for speaking, so NPCs treat it as the player talking
    // Empty text is not typing, so sending or clearing the field ends it at once
    public bool IsTyping => input.interactable && input.text.Length > 0 && Time.time - lastKeyTime < typingGraceSeconds;

    private void Awake()
    {
        input = GetComponentInChildren<TMP_InputField>();
        input.onSubmit.AddListener(OnSubmit);
        input.onValueChanged.AddListener(_ => lastKeyTime = Time.time);
        // Button OnClick is empty in the scene; Enter alone is easy to miss in Game view
        inputBtn = GetComponentInChildren<Button>();
        if (inputBtn != null) inputBtn.onClick.AddListener(() => OnSubmit(input.text));
    }

    public void SetActiveSending(bool isActive)
    {
        input.interactable =    isActive;
        if(inputBtn != null) inputBtn.interactable = isActive;
        // Disabling the field drops focus, so give it back when typing is allowed again
        if (isActive) input.ActivateInputField();
    }

    private void OnSubmit(string txt)
    {
        if (string.IsNullOrWhiteSpace(txt) || !CanSend) return;

        LookCast look = Camera.main != null ? Camera.main.GetComponent<LookCast>() : null;
        NPC nurse = null;
        if (look != null && !look.TryChoose(txt, out nurse, out string reason))
        {
            AddChat("System: " + reason);
            // Keep focus so Enter sends again after they look at someone
            input.ActivateInputField();
            return;
        }

        AddChat(nurse != null ? "to " + nurse.name + ": " + txt : "You: " + txt);
        input.text = string.Empty;
        // Enter deselects the field by default; reselect so the next message can be typed right away
        input.ActivateInputField();

        OnTextSent?.Invoke(txt);
    }

    // Returns the message so a caller can keep updating it, like DialoguePlayer typing a line
    public ChatMessage AddChat(string txt)
    {
        ChatMessage message = Instantiate(messagePrefab, chatContent);
        message.SetText(txt);
        ScrollToBottom();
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
}