using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public class TalkingHandsGesture : IGestureHandler
{
    public string Name => "talkingHands";

    public string Layer => "hands";
    private readonly int[] animHashes =
    {
        Animator.StringToHash("talkingHands"),
        Animator.StringToHash("talkingHands1"),
        Animator.StringToHash("talkingHands2"),
        Animator.StringToHash("talkingHands3"),
        Animator.StringToHash("talkingHands4")
    };
    public IEnumerator Execute(AgentSystem ctx, ActionData talkData, IReadOnlyDictionary<string, string> args, NPC agent)
    {
        int layer = (int)NPC_AnimLayer.Gestures;
        int animHash = animHashes[Random.Range(0, animHashes.Length)];
        agent.Anim.CrossFadeInFixedTime(animHash, .25f, layer);
        yield return Utils.MonitorAnimatorState(agent.Anim, animHash, layer, timeout: 10);
    }
}
