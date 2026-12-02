using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public class TalkingHandsGesture : IGestureHandler
{
    public string Name => "talkingHands";

    public string Layer => "hands";
    private readonly int animHash = Animator.StringToHash("talkingHands");

    public IEnumerator Execute(AgentSystem ctx, ActionData talkData, IReadOnlyDictionary<string, string> args, NPC agent)
    {
        int layer = (int)NPC_AnimLayer.Gestures;
        agent.Anim.CrossFadeInFixedTime(animHash, .25f, layer);
        yield return Utils.MonitorAnimatorState(agent.Anim, animHash, layer, timeout: 10);
    }
}
