using System;
using System.Collections.Generic;
using UnityEngine;

// When the player has been idle, an NPC says a designer-written line. No model call
// While a tutorial step is open the line is about that step, after the tutorial it is about the current checkpoint.
// The first nudge on a step or checkpoint is an open question, so answering "yes" does not move things on.
// Every later one there is a hint that names what is missing
// Add this component only to scenes that play the scenario
public class IdleNudge : MonoBehaviour
{
    [Serializable]
    public class CheckpointLines
    {
        // id from Backend/scenario/checkpoints.json
        public int checkpoint;
        // Exact name of the NPC that says the line
        public string speaker;
        // First nudge at this checkpoint: a question that names no procedure. One is picked at random
        [TextArea] public string[] openLines;
        // Later nudges at this checkpoint: says what is missing, so the player can give the order.
        // One is picked at random. Gesture tags work as in a talk action
        [TextArea] public string[] hintLines;
    }

    // Model action ids count up from 0, so a negative id never clashes with one still in the list
    const int NudgeActionId = -1;
    // After this many nudges in one silence it waits for the player, so an empty room does not keep talking
    const int MaxNudgesPerSilence = 2;

    [SerializeField] AgentSystem system;
    // Optional. While a step is open, the nudge uses that step's lines instead of the checkpoint's,
    // because a case nudge could make an NPC use up an item a later step needs
    [SerializeField] UserTestLoop tutorial;
    // Seconds without a player message, while nothing runs, before each nudge
    [SerializeField] float idleSeconds = 30f;
    // A checkpoint without an entry gets no nudge, for example the last one
    [SerializeField] List<CheckpointLines> nudges = new();

    float idleTime;
    // Cleared when the player sends a message
    int nudgesThisSilence;
    // Cleared when the step or checkpoint changes, not by a player message, so "yes" to the open question still leads to the hint
    int nudgesThisTopic;
    UserTestLoop.Step stepSeen;
    int checkpointSeen;
    // So the same line never plays twice in a row
    string lastLine;

    void Start()
    {
        if (system == null || system.chatManager == null)
        {
            Debug.LogError("IdleNudge needs an AgentSystem with a ChatManager, so no nudges will play");
            enabled = false;
            return;
        }
        system.chatManager.OnTextSent.AddListener(OnPlayerMessage);
    }

    void OnDestroy()
    {
        if (system != null && system.chatManager != null)
            system.chatManager.OnTextSent.RemoveListener(OnPlayerMessage);
    }

    void OnPlayerMessage(string message)
    {
        idleTime = 0f;
        nudgesThisSilence = 0;
    }

    UserTestLoop.Step CurrentStep => tutorial != null ? tutorial.CurrentStep : null;

    void Update()
    {
        // Nothing is left to nudge about after the end
        if (system.ScenarioFinished) return;
        if (CurrentStep != stepSeen || system.CurrentCheckpoint != checkpointSeen)
        {
            stepSeen = CurrentStep;
            checkpointSeen = system.CurrentCheckpoint;
            nudgesThisTopic = 0;
        }
        // Waiting for NPCs to finish acting is not idling, and typing counts as the player speaking
        if (!system.IsSettled || system.chatManager.IsTyping)
        {
            idleTime = 0f;
            return;
        }
        idleTime += Time.deltaTime;
        if (nudgesThisSilence >= MaxNudgesPerSilence || idleTime < idleSeconds) return;

        idleTime = 0f;
        nudgesThisSilence++;
        Nudge();
        nudgesThisTopic++;
    }

    void Nudge()
    {
        string speaker;
        string[] openLines;
        string[] hintLines;
        UserTestLoop.Step step = CurrentStep;
        if (step != null)
        {
            // A step without lines gets no nudge. Falling back to the case lines could break a later step
            speaker = step.speaker;
            openLines = step.openLines;
            hintLines = step.hintLines;
        }
        else
        {
            CheckpointLines entry = nudges.Find(n => n.checkpoint == system.CurrentCheckpoint);
            if (entry == null) return;
            speaker = entry.speaker;
            openLines = entry.openLines;
            hintLines = entry.hintLines;
        }

        string[] lines = nudgesThisTopic == 0 ? openLines : hintLines;
        // With only one level filled in, that one is used
        if (lines == null || lines.Length == 0) lines = openLines;
        if (lines == null || lines.Length == 0) lines = hintLines;
        if (lines == null || lines.Length == 0) return;

        string line;
        do line = lines[UnityEngine.Random.Range(0, lines.Length)];
        while (lines.Length > 1 && line == lastLine);
        lastLine = line;

        // Played as a normal talk, so it shows in the chat and lands in the history the model and the judge read
        var talk = new ActionData
        {
            id = NudgeActionId,
            name = "talk",
            agent = speaker,
            parameters = new[] { line, "user", "false" },
            runAfter = new int[0],
        };
        string error = system.AnimationLibrary.PlayAnimation(system, talk);
        if (error != null)
        {
            Debug.LogError($"Idle nudge failed: {error}");
            system.chatManager.AddChat("System: Idle nudge failed: " + error);
        }
    }
}
