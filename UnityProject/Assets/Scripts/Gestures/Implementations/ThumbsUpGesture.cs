using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public class ThumbsUpGesture : IGestureHandler
{
    public string Name => "thumbs_up";

    public string Layer => "hands";

    private readonly int animHash = Animator.StringToHash("thumbs_up");

    private const float FadeIn = 0.25f;

    public IEnumerator Execute(AgentSystem ctx, ActionData talkData, IReadOnlyDictionary<string, string> args, NPC agent)
    {
        int layer = (int)NPC_AnimLayer.Gestures;
        Animator anim = agent.Anim;

        anim.CrossFadeInFixedTime(animHash, FadeIn, layer);

        yield return Utils.MonitorAnimatorState(anim, animHash, layer);
    }
}