using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public class ThumbsUpGesture : IGestureHandler
{
    public string Name => "thumbs_up";

    public string Layer => "hands";
    private readonly int animHash = Animator.StringToHash("thumbs_up");

    public IEnumerator Execute(AgentSystem ctx, ActionData talkData, IReadOnlyDictionary<string, string> args, NPC agent)
    {
        agent.Anim.Play(animHash, (int)NPC_AnimLayer.Gestures);
        yield return Utils.MonitorAnimatorState(agent.Anim, animHash, (int)NPC_AnimLayer.Gestures);
    }
}
