using System;
using UnityEngine;

public class GrabReceiver : MonoBehaviour
{
    public event Action OnGrabPoint;
    public void GrabPoint() => OnGrabPoint?.Invoke();

    public event Action<string> EventRelay;
    public void RelayEvent(string eventName) => EventRelay?.Invoke(eventName);

    Animator anim;
    void Awake() => anim = GetComponent<Animator>();

    static readonly int TurnInPlaceHash = Animator.StringToHash("TurnInPlace");

    // --- Turn correction -------------------------------------------------
    [SerializeField, Range(0f, 0.5f)] float correctionStartT = 0.15f;
    [SerializeField, Range(0.5f, 1f)] float correctionFinishT = 0.75f;

    bool correcting;
    float targetYaw;
    float prevNormalizedTime;
    bool hasTurnStateStarted;

    public void BeginTurnCorrection(float worldYaw)
    {
        targetYaw = worldYaw;
        prevNormalizedTime = 0f;
        hasTurnStateStarted = false;
        correcting = true;
    }

    public void EndTurnCorrection() => correcting = false;

    void OnAnimatorMove()
    {
        Transform root = transform.parent;
        Quaternion predicted = root.rotation * anim.deltaRotation;

        if (correcting && TryGetTurnNormalizedTime(out float t))
        {
            if (!hasTurnStateStarted)
            {
                hasTurnStateStarted = true;
                prevNormalizedTime = t;
            }

            float dtNorm = Mathf.Max(0f, t - prevNormalizedTime);
            prevNormalizedTime = t;

            float fraction = 0f;
            if (t >= correctionFinishT)
            {
                fraction = 1f;
            }
            else if (dtNorm > 0f)
            {
                float remainingNorm = Mathf.Max(dtNorm, correctionFinishT - (t - dtNorm));
                float linearStep = Mathf.Clamp01(dtNorm / remainingNorm);
                float ramp = Mathf.SmoothStep(correctionStartT, correctionFinishT, t);
                fraction = linearStep * ramp;
            }

            if (fraction > 0f)
            {
                float remaining = Mathf.DeltaAngle(predicted.eulerAngles.y, targetYaw);
                predicted = Quaternion.Euler(0f, remaining * fraction, 0f) * predicted;
            }
        }

        root.rotation = predicted;
    }

    bool TryGetTurnNormalizedTime(out float normalizedTime)
    {
        AnimatorStateInfo cur = anim.GetCurrentAnimatorStateInfo(0);
        if (cur.shortNameHash == TurnInPlaceHash)
        {
            normalizedTime = cur.normalizedTime;
            return true;
        }

        if (anim.IsInTransition(0))
        {
            AnimatorStateInfo next = anim.GetNextAnimatorStateInfo(0);
            if (next.shortNameHash == TurnInPlaceHash)
            {
                normalizedTime = next.normalizedTime;
                return true;
            }
        }

        normalizedTime = 0f;
        return false;
    }
}