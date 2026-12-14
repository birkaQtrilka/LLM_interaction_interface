using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public class GenericHeadGesture : IGestureHandler
{
    public string Name => "simpleHeadGesture";

    public string Layer => "head";

    public IEnumerator Execute(AgentSystem ctx, ActionData talkData, IReadOnlyDictionary<string, string> args, NPC agent)
    {
        string name = args["name"];
        agent.Anim.Play(name, (int)NPC_AnimLayer.Head);

        return Utils.MonitorAnimatorState(agent.Anim, name, (int)NPC_AnimLayer.Head);
    }
}

public class  GenericHandGesture : IGestureHandler 
{
    public string Name => "simpleHandGesture";

    public string Layer => "hands";
    
    public IEnumerator Execute(AgentSystem ctx, ActionData talkData, IReadOnlyDictionary<string, string> args, NPC agent)
    {
        string name = args["name"];
        agent.Anim.Play(name, (int)NPC_AnimLayer.Gestures);
    
        return Utils.MonitorAnimatorState(agent.Anim, name, (int)NPC_AnimLayer.Gestures);
    }
}