using UnityEngine;

public class UseObjectTest : MyTest
{
    [SerializeField] string agentName = "Nurse";
    [SerializeField] string script = "Laptop";
    [SerializeField] string useOn = "Tom";
    private void Start()
    {
        NoParameterGesture(script, useOn, agentName);
    }

    [ContextMenu("No Parameter Gesture")]
    public void Use()
    {
        NoParameterGesture(script, useOn, agentName);
    }

    public void NoParameterGesture(string itemName, string useOn, string agentName)
    {
        var system = FindAnyObjectByType<AgentSystem>();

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

        int id = 0;
        string res;
        res = system.AnimationLibrary.PlayAnimation(system,
            new ActionData
            {
                id = id++,
                name = "moveTo",
                agent = agentName,
                parameters = new string[] { itemName }
                
            }
        );
        if(res != null) { Debug.LogError(res); return; }
        res = system.AnimationLibrary.PlayAnimation(system,
            new ActionData
            {
                id = id++,
                name = "grab",
                agent = agentName,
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
                agent = agentName,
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
                agent = agentName,
                runAfter = new int[] { id -2},
                parameters = new string[] { useOn }
            }
        );
        if (res != null) { Debug.LogError(res); return; }

        Debug.Log(system.AnimationLibrary.ShowAnimationActions());
    }
}
