using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

public class UserTestLoop : MonoBehaviour
{
    public enum StepGoal
    {
        Talk,
        Grab,
        PlaceOn,
        MoveToSpot,
        // The item must leave the hand that held it when the message was sent
        HandOff,
        // Some agent must be on a marked spot they were not on when the message was sent
        ArriveAtSpot,
        // Some agent must use the item after the message was sent. The target does not matter
        Used,
    }

    [Serializable]
    public class Step
    {
        public string instruction;
        public StepGoal goal;
        public string targetName;
        public string surfaceName;
        // Idle nudge while this step is open, see IdleNudge. Exact name of the NPC that says it
        public string speaker;
        // First nudge: an open line. Later nudges: a hint that names what the step needs
        [TextArea] public string[] openLines;
        [TextArea] public string[] hintLines;
    }

    [SerializeField] AgentSystem agentSystem;
    [SerializeField] PanelRenderer panelRenderer;
    [SerializeField] LLMBackend llmBackend;
    [SerializeField] Step[] steps;
    // For scenario scenes: the steps show during the case, and the end form stays hidden until the scenario ends
    [SerializeField] bool waitForScenarioEnd;
    // Set by ShowEndForm, which both the scenario end and the context menu call
    bool endRequested;

    int current;
    bool waiting;
    // The open step, or null once the last step passed or the end form is shown. IdleNudge reads it
    public Step CurrentStep => steps != null && current < steps.Length ? steps[current] : null;
    // Who held the handoff item when this message was sent
    NPC holderAtSend;
    // Spot each agent occupied when this message was sent. Null means none
    readonly List<(NPC agent, string spot)> placesAtSend = new();
    // History length when this message was sent, so only newer uses count
    int historyAtSend;
    Label stepLabel;
    Label instructionLabel;
    Label statusLabel;
    Label formStatus;
    VisualElement hud;
    VisualElement complete;
    Button confirmButton;

    // The artist's questionnaire, word for word. Index 0 is about the whole session, 1 to 11 are the movements a to k
    static readonly string[] ScoreQuestions =
    {
        "Does the general interaction look natural?",
        "a. The NPC in an idle state",
        "b. The NPC making non-verbal talking motions, like hand movements and looking at the player",
        "c. The NPC giving non-verbal listening cues during the conversation, including head movements and hand movements",
        "d. The NPC walking through the scene",
        "e. The NPC turning in the scene",
        "f. The NPC pointing to an object",
        "g. The NPC interacting with objects",
        "h. The NPC grabbing and holding the syringe",
        "i. The NPC using the syringe",
        "j. The NPC grabbing and holding the tray",
        "k. The NPC showing something on the tray",
    };
    static readonly string[] OpenQuestions =
    {
        "Are there any movements that look unnatural or out of place?",
        "Are there any movements that lack detail?",
        "What movements/animations do you think are lacking on the NPC?",
    };
    // -1 is not answered yet, 0 is "Didn't see it", 1 to 5 is the score
    readonly int[] scores = new int[ScoreQuestions.Length];
    readonly TextField[] openFields = new TextField[OpenQuestions.Length];
    // Every button and field of the form, so they can all be locked after saving
    readonly List<VisualElement> formInputs = new();

    void OnEnable()
    {
        panelRenderer.RegisterUIReloadCallback(OnUIReload);
        agentSystem.ScenarioEnded += ShowEndForm;
        if (agentSystem.chatManager != null)
        {
            agentSystem.chatManager.OnTextSent.AddListener(OnUserMessage);
        }
    }

    void OnDisable()
    {
        if (panelRenderer != null)
        {
            panelRenderer.UnregisterUIReloadCallback(OnUIReload);
        }
        if (agentSystem != null)
        {
            agentSystem.ScenarioEnded -= ShowEndForm;
        }
        if (agentSystem != null && agentSystem.chatManager != null)
        {
            agentSystem.chatManager.OnTextSent.RemoveListener(OnUserMessage);
        }
        if (confirmButton != null)
        {
            confirmButton.clicked -= OnConfirm;
        }
    }

    [ContextMenu("Show end form")]
    void ShowEndForm()
    {
        if (steps == null) return;
        endRequested = true;
        current = steps.Length;
        waiting = false;
        ShowCurrent();
    }

    void OnUIReload(PanelRenderer renderer, VisualElement root, int version)
    {
        if (confirmButton != null)
        {
            confirmButton.clicked -= OnConfirm;
        }

        hud = root.Q("hud");
        complete = root.Q("complete");
        stepLabel = root.Q<Label>("step-label");
        instructionLabel = root.Q<Label>("instruction");
        statusLabel = root.Q<Label>("status");
        formStatus = root.Q<Label>("form-status");
        confirmButton = root.Q<Button>("confirm");
        VisualElement questions = root.Q("questions");
        if (questions != null) BuildQuestions(questions);
        if (confirmButton != null) confirmButton.clicked += OnConfirm;
        ShowCurrent();
    }

    // The rows are made here from the question lists, so the UXML only holds an empty container
    void BuildQuestions(VisualElement container)
    {
        container.Clear();
        formInputs.Clear();

        for (int q = 0; q < ScoreQuestions.Length; q++)
        {
            if (q == 1) container.Add(MakeLabel("Do the following interactions and the shown motions look natural?", "section"));
            container.Add(MakeLabel(ScoreQuestions[q], "question"));

            scores[q] = -1;
            VisualElement row = new VisualElement();
            row.AddToClassList("score");
            List<Button> choices = new();
            for (int s = 1; s <= 5; s++)
                AddChoice(row, choices, q, s, s.ToString());
            // The general question is about the whole session, so everyone saw it
            if (q > 0) AddChoice(row, choices, q, 0, "Didn't see it");
            container.Add(row);
        }

        for (int i = 0; i < OpenQuestions.Length; i++)
        {
            container.Add(MakeLabel(OpenQuestions[i], "question"));
            container.Add(MakeLabel("Optional", "optional"));
            TextField field = new TextField { multiline = true };
            field.AddToClassList("note");
            openFields[i] = field;
            formInputs.Add(field);
            container.Add(field);
        }
    }

    static Label MakeLabel(string text, string className)
    {
        Label label = new Label(text);
        label.AddToClassList(className);
        return label;
    }

    void AddChoice(VisualElement row, List<Button> choices, int question, int score, string text)
    {
        Button button = new Button { text = text };
        button.AddToClassList("score-choice");
        if (score == 0) button.AddToClassList("unseen");
        // Only the clicked button in this row stays highlighted
        button.clicked += () =>
        {
            scores[question] = score;
            foreach (Button other in choices) other.RemoveFromClassList("selected");
            button.AddToClassList("selected");
        };
        choices.Add(button);
        formInputs.Add(button);
        row.Add(button);
    }

    void OnConfirm()
    {
        if (llmBackend == null)
        {
            if (formStatus != null) formStatus.text = "The form is not set up";
            return;
        }
        foreach (int score in scores)
        {
            if (score >= 0) continue;
            formStatus.text = "Answer every scale question. Choose Didn't see it for a movement you did not see";
            return;
        }

        string[] answers = new string[OpenQuestions.Length];
        for (int i = 0; i < answers.Length; i++)
            answers[i] = openFields[i] != null ? openFields[i].value : "";

        confirmButton.SetEnabled(false);
        formStatus.text = "Saving...";
        string error = llmBackend.SubmitFeedback(ScoreQuestions, scores, OpenQuestions, answers);
        if (error != null)
        {
            Debug.LogError(error);
            confirmButton.SetEnabled(true);
            formStatus.text = "Could not save. Try again";
            return;
        }

        foreach (VisualElement input in formInputs) input.SetEnabled(false);
        formStatus.text = "Saved";
    }

    void OnUserMessage(string message)
    {
        if (waiting || current >= steps.Length) return;
        StartCoroutine(AfterTurn());
    }

    IEnumerator AfterTurn()
    {
        waiting = true;
        Step step = steps[current];
        if (step.goal == StepGoal.HandOff)
            holderAtSend = FindHolder(step.targetName);
        if (step.goal == StepGoal.ArriveAtSpot)
            SnapshotPlaces();
        if (step.goal == StepGoal.Used)
            historyAtSend = agentSystem.contextLibrary.History.Count;
        statusLabel.text = "Waiting...";

        yield return null;
        // One check, not one wait after another: a rejected plan goes back to the model,
        // and the step must be judged on the new plan, not on the one that failed
        yield return new WaitUntil(() => !agentSystem.IsBusy && !agentSystem.TurnPending
                                         && agentSystem.AnimationLibrary.animations.Count == 0);

        if (StepPassed(steps[current]))
        {
            current++;
            ShowCurrent();
        }
        else
        {
            statusLabel.text = "That did not finish this step. Try again";
        }

        waiting = false;
    }

    void ShowCurrent()
    {
        if (hud == null || complete == null) return;

        if (current >= steps.Length)
        {
            hud.AddToClassList("hidden");
            // Scenario scenes keep the form hidden until the case ends, even when all steps are done
            if (waitForScenarioEnd && !endRequested) complete.AddToClassList("hidden");
            else complete.RemoveFromClassList("hidden");
            return;
        }

        complete.AddToClassList("hidden");
        hud.RemoveFromClassList("hidden");
        stepLabel.text = $"{current + 1} / {steps.Length}";
        instructionLabel.text = steps[current].instruction;
        statusLabel.text = "";
    }

    bool StepPassed(Step step)
    {
        return step.goal switch
        {
            StepGoal.Talk => LastHas("talk", null),
            StepGoal.Grab => FindHolder(step.targetName) != null,
            StepGoal.PlaceOn => IsOnSurface(agentSystem.contextLibrary, step.targetName, step.surfaceName),
            StepGoal.MoveToSpot => SomeAgentNear(step.targetName),
            StepGoal.HandOff => HandedOff(step.targetName),
            StepGoal.ArriveAtSpot => SomeAgentChangedSpot(),
            StepGoal.Used => UsedSinceSend(step.targetName),
            _ => false,
        };
    }

    // Use.cs writes "Nurse used Ventilator" or "Nurse used Syringe on Tom" when a use finishes
    bool UsedSinceSend(string itemName)
    {
        IReadOnlyList<string> history = agentSystem.contextLibrary.History;
        for (int i = historyAtSend; i < history.Count; i++)
        {
            foreach (NPC agent in agentSystem.contextLibrary.agents)
            {
                string used = agent.name + " used " + itemName;
                if (history[i] == used || history[i].StartsWith(used + " on ")) return true;
            }
        }
        return false;
    }

    bool HandedOff(string itemName)
    {
        NPC now = FindHolder(itemName);
        return holderAtSend != null && now != null && now != holderAtSend;
    }

    public bool IsOnSurface(ContextLibrary ctx, string itemName, string surfaceName)
    {
        ContextItem surface = ctx.environment.Find(x => x.GetName() == surfaceName);
        if (surface == null) return false;

        surface.RecalculateBounds();
        surface.FindNeighbors();
        Transform item = null;
        if (surface.neighbors != null)
        {
            foreach (Transform neighbor in surface.neighbors)
            {
                if (neighbor != null && neighbor.name == itemName)
                {
                    item = neighbor;
                    break;
                }
            }
        }
        if (item == null) return false;

        Bounds box = surface.boundingBox;
        Vector3 p = item.position;
        return p.y >= box.max.y
            && p.x >= box.min.x && p.x <= box.max.x
            && p.z >= box.min.z && p.z <= box.max.z;
    }

    // A finished moveTo reserves a ring at the body radius plus half a metre, then may sample that far again
    const float SpotReach = 1.6f;

    public bool IsNearSpot(ContextLibrary ctx, NPC agent, string spotName, float maxDistance = SpotReach)
    {
        ContextItem spot = ctx.spots.Find(x => x.GetName() == spotName);
        if (spot == null || agent == null) return false;

        Vector3 npcPos = agent.transform.position;
        npcPos.y = 0;
        Vector3 spotPos = spot.transform.position;
        spotPos.y = 0;
        return Vector3.Distance(npcPos, spotPos) < maxDistance;
    }

    bool LastHas(string actionName, string target)
    {
        var last = agentSystem.LastActions;
        if (last?.actions == null) return false;

        foreach (var action in last.actions)
        {
            if (action.name != actionName) continue;
            if (string.IsNullOrEmpty(target)) return true;
            if (action.parameters != null && action.parameters.Length > 0 && action.parameters[0] == target)
            {
                return true;
            }
        }

        return false;
    }

    NPC FindHolder(string itemName)
    {
        foreach (NPC npc in agentSystem.contextLibrary.agents)
        {
            if (IsHolding(itemName, npc)) return npc;
        }
        return null;
    }

    bool IsHolding(string itemName, NPC npc)
    {
        if (npc == null) return false;
        Transform right = npc.GetItem();
        return NameIs(right, itemName);
    }

    static bool NameIs(Transform item, string itemName)
    {
        return item != null && item.name == itemName;
    }

    bool SomeAgentNear(string spotName)
    {
        foreach (NPC agent in agentSystem.contextLibrary.agents)
        {
            if (string.IsNullOrEmpty(spotName))
            {
                if (SpotOf(agent) != null) return true;
            }
            else if (IsNearSpot(agentSystem.contextLibrary, agent, spotName))
            {
                return true;
            }
        }
        return false;
    }

    void SnapshotPlaces()
    {
        placesAtSend.Clear();
        foreach (NPC agent in agentSystem.contextLibrary.agents)
            placesAtSend.Add((agent, SpotOf(agent)));
    }

    bool SomeAgentChangedSpot()
    {
        foreach (NPC agent in agentSystem.contextLibrary.agents)
        {
            string now = SpotOf(agent);
            if (now == null) continue;
            string before = null;
            foreach ((NPC who, string spot) in placesAtSend)
            {
                if (who == agent) before = spot;
            }
            if (now != before) return true;
        }
        return false;
    }

    string SpotOf(NPC agent)
    {
        ContextLibrary ctx = agentSystem.contextLibrary;
        foreach (ContextItem spot in ctx.spots)
        {
            if (IsNearSpot(ctx, agent, spot.GetName())) return spot.GetName();
        }
        return null;
    }
}
