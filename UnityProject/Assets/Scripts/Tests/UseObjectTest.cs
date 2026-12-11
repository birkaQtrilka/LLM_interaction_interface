using UnityEngine;

public class UseObjectTest : MyTest
{
    [TextArea]
    [SerializeField] string script = "Laptop";
    [SerializeField] string useOn = "Tom";
    private void Start()
    {
        NoParameterGesture(script, useOn);
    }

    [ContextMenu("No Parameter Gesture")]
    public void Use()
    {
        NoParameterGesture(script, useOn);
    }

    public void NoParameterGesture(string itemName, string useOn)
    {
        var agents = FindObjectsByType<NPC>();
        var system = FindAnyObjectByType<AgentSystem>();
        if (agents == null || agents.Length == 0)
        {
            Debug.LogWarning("No agents found");
            return;
        }
        if(system.GetObject(itemName) == null)
        {
            Debug.LogWarning($"No object with name '{itemName}' found in the context library");
            return;
        }
        if (system.GetAnim(0) != null)
        {
            Debug.LogWarning($"Animation with id 0 already exists in the animation library");
            return;
        }

        var agent = agents[0];
        int id = 0;
        string res;
        res = system.AnimationLibrary.PlayAnimation(system,
            new ActionData
            {
                id = id++,
                name = "moveTo",
                agent = agent.name,
                parameters = new string[] { itemName }
                
            }
        );
        if(res != null) { Debug.LogError(res); return; }
        res = system.AnimationLibrary.PlayAnimation(system,
            new ActionData
            {
                id = id++,
                name = "grab",
                agent = agent.name,
                runAfter = new int[] { id -2},
                parameters = new string[] { itemName }
            }
        );
        if (res != null) { Debug.LogError(res); return; }

        res = system.AnimationLibrary.PlayAnimation(system,
            new ActionData
            {
                id = id++,
                name = "moveTo",
                agent = agent.name,
                runAfter = new int[] { id -2},
                parameters = new string[] { useOn }
            }
        );
        if (res != null) { Debug.LogError(res); return; }

        res = system.AnimationLibrary.PlayAnimation(system,
            new ActionData
            {
                id = id++,
                name = "use",
                agent = agent.name,
                runAfter = new int[] { id -2},
                parameters = new string[] { useOn }
            }
        );
        if (res != null) { Debug.LogError(res); return; }

        Debug.Log(system.AnimationLibrary.ShowAnimationActions());
    }
}
