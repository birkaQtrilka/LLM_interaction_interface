using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public class PointGesture : IGestureHandler
{
    public string Name => "point";
    public string Layer => "hands";
    public const float POINT_OFFSET = 0.0f;
    public IEnumerator Execute(
        AgentSystem ctx,
        ActionData talkData,
        IReadOnlyDictionary<string, string> args,
        NPC agent)
    {
        string target = args.ContainsKey("target") ? args["target"] : null;
        if (string.IsNullOrEmpty(target))
        {
            Debug.LogWarning("No target specified for point gesture.");
            yield break;
        }

        // Pointing uses the right arm, skip it when that hand holds an item
        // A reach that is already running is handled by GrabIK.GestureRoutine
        if (agent.Hand != null && agent.Hand.State != HandState.Empty)
        {
            Debug.Log($"{agent.name} skips pointing at {target}: right hand is busy.");
            yield break;
        }

        bool started = false;
        Transform spot = ctx.GetAny(target);

        if (spot == null)
        {
            Debug.LogWarning($"Target {target} not found for point gesture.");
            yield break;
        }

        yield return ReachAnimation(agent, AimPoint(spot), (t) =>
        {
            if (!started && t > .8f)
            {
                started = true;
                agent.Anim.Play("point", (int)NPC_AnimLayer.Gestures);
            }
        }, waitAfterReach: 2);
    }

    // Middle of what the player sees. The pivot is often on the floor, for an NPC at its feet
    static Vector3 AimPoint(Transform target)
    {
        Renderer[] renderers = target.GetComponentsInChildren<Renderer>();
        if (renderers.Length == 0) return target.position;
        Bounds bounds = renderers[0].bounds;
        foreach (Renderer r in renderers) bounds.Encapsulate(r.bounds);
        return bounds.center;
    }

    public static IEnumerator ReachAnimation(NPC agent, Vector3 aim, System.Action<float> onReach, float waitAfterReach = 0)
    {
        float lookSeconds = waitAfterReach + 2f;
        System.Func<Vector3> getSpot = () => spot != null ? spot.position : agent.transform.position + agent.transform.forward;

        // A/B control: no arm IK, only the plain Gestures-layer clip
        if (agent.Hand != null && agent.Hand.ControlMode)
        {
            yield return MovementActions.FaceOrLook(agent, getSpot, lookSeconds);
            onReach?.Invoke(1f);
            yield return new WaitForSeconds(waitAfterReach);
            agent.Anim.CrossFadeInFixedTime("Empty", 0.2f, (int)NPC_AnimLayer.Gestures);
            yield break;
        }

        GrabIK armAnimator = agent.Hand != null ? agent.Hand.IK : null;
        if (armAnimator == null)
        {
            Debug.LogWarning($"Agent {agent.name} does not have a GrabIK component for arm animation.");
            yield break;
        }

        // Reuses centralized turning calculation logic
        yield return MovementActions.FaceOrLook(agent, getSpot, lookSeconds);

        // Reuses kinematics offset and pointing calculations encapsulated directly in GrabIK
        Pos targetPose = armAnimator.CalculatePointPose(aim);

        // The hand shape fades out when the arm lowers, or at once when an action takes the arm over
        yield return armAnimator.GestureRoutine(targetPose, waitAfterReach, onReach,
            () => agent.Anim.CrossFadeInFixedTime("Empty", 0.2f, (int)NPC_AnimLayer.Gestures));
    }
}