using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

public class GestureTest : MyTest
{
    [TextArea]
    [SerializeField] string[] script = new string[] { "I want to do a nod[nod] gesture NOW" };
    [SerializeField]
    string[] gestures = new string[]
    {
        "[nod]",
        "[simpleHeadGesture name=\"HeadShake\"]",
        "[simpleHandGesture name=\"Wave\"]"
    };

    [Tooltip("Optional pause in seconds after each gesture finishes before playing the next.")]
    [SerializeField] float delayBetweenGestures = 0.5f;
    [SerializeField] bool withTalking = false;

    int nextActionId = 0;

    private void OnEnable()
    {
        if (withTalking)
        {
            NoParameterGesture();
        }
        else
        {
            RunGestureQueue();
        }

    }

    [ContextMenu("Run Gesture Test")]
    public void RunGestureQueue()
    {
        var agents = FindObjectsByType<NPC>();
        var system = FindAnyObjectByType<AgentSystem>();

        if (agents == null || agents.Length == 0)
        {
            Debug.LogWarning("No agents found");
            return;
        }
        if (system == null || system.AnimationLibrary == null)
        {
            Debug.LogWarning("No AgentSystem or AnimationLibrary found");
            return;
        }
        if (system.GetAnim(nextActionId) != null) return;

        var parameters = new List<string>(gestures);
        if (delayBetweenGestures > 0f)
            parameters.Add($"delay={delayBetweenGestures.ToString(CultureInfo.InvariantCulture)}");

        var agent = agents[0];
        system.AnimationLibrary.PlayAnimation(system,
            new ActionData
            {
                id = nextActionId++,
                name = "gestureTest",
                agent = agent.name,
                parameters = parameters.ToArray()
            }
        );
    }
    
    
    void NoParameterGesture()
    {
        var agents = FindObjectsByType<NPC>();
        var system = FindAnyObjectByType<AgentSystem>();
        if (agents == null || agents.Length == 0)
        {
            Debug.LogWarning("No agents found");
            return;
        }
        if (system.GetAnim(0) != null) return;

        var agent = agents[0];
        system.AnimationLibrary.PlayAnimation(system,
            new ActionData
            {
                id = 0,
                name = "talk",
                agent = agent.name,
                parameters = new string[] { script[0], "user", "false" }
            }
        );
    }
}
