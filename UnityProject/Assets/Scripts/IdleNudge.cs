using System;
using System.Collections.Generic;
using UnityEngine;

// When the player has been idle, an NPC says a designer-written line for the current checkpoint. No model call
// The first nudge at a checkpoint is an open question, so answering "yes" does not move the case on.
// Every later one at that checkpoint is a hint that names what is missing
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
    // Optional. While its steps are left there is no nudge, because a nudge could make an NPC use up an item a later step needs
    [SerializeField] UserTestLoop tutorial;
    // Seconds without a player message, while nothing runs, before each nudge
    [SerializeField] float idleSeconds = 30f;
    // A checkpoint without an entry gets no nudge, for example the last one
    [SerializeField] List<CheckpointLines> nudges = new();

    float idleTime;
    // Cleared when the player sends a message
    int nudgesThisSilence;
    // Cleared when the case reaches a new checkpoint, not by a player message, so "yes" to the open question still leads to the hint
    int nudgesThisCheckpoint;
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

    void Update()
    {
        // Nothing is left to nudge about after the end
        if (system.ScenarioFinished) return;
        if (system.CurrentCheckpoint != checkpointSeen)
        {
            checkpointSeen = system.CurrentCheckpoint;
            nudgesThisCheckpoint = 0;
        }
        // Waiting for NPCs to finish acting is not idling, and neither is doing the tutorial steps.
        // The timer stays at 0, so the first nudge does not fire the moment the tutorial ends
        if (!system.IsSettled || (tutorial != null && tutorial.StepsLeft))
        {
            idleTime = 0f;
            return;
        }
        idleTime += Time.deltaTime;
        if (nudgesThisSilence >= MaxNudgesPerSilence || idleTime < idleSeconds) return;

        idleTime = 0f;
        nudgesThisSilence++;
        Nudge();
        nudgesThisCheckpoint++;
    }

    void Nudge()
    {
        CheckpointLines entry = nudges.Find(n => n.checkpoint == system.CurrentCheckpoint);
        if (entry == null) return;

        string[] lines = nudgesThisCheckpoint == 0 ? entry.openLines : entry.hintLines;
        // A checkpoint with only one level filled in uses that one
        if (lines == null || lines.Length == 0) lines = entry.openLines;
        if (lines == null || lines.Length == 0) lines = entry.hintLines;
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
            agent = entry.speaker,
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
