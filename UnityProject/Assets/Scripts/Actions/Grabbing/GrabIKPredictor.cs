using UnityEngine;

/// <summary>
/// Analytic model of what GrabIK.ReachRoutine does over time. No scene access, so it is cheap
/// enough to run every repaint. It mirrors the formulas in GrabIK, so if you change the
/// routine's timing logic, change this too.
/// </summary>
public class GrabIKPrediction
{
    public const float Step = 1f / 120f;

    // Channels sampled every Step seconds. crouch is in metres.
    public float[] arm, lean, crouch, twist;

    // Key times (seconds since the reach started)
    public float reachEnd;        // hand arrives (reachDuration)
    public float leanEnd;         // initial lean ramp finished (reachDuration * leanFirstFraction)
    public float extraLeanStart;  // moment the system decides to lean further
    public float leanSettled;     // shoulder has stopped moving (crouch depth may be measured)
    public float crouchStart;     // crouch authorised
    public float crouchEnd;
    public float contact;         // onContact fires
    public float blendEnd;        // everything back to rest

    public float requestedLean, finalLean, crouchDepth;
    public bool hasLean, crouchNeeded, extraLean, capped, unreachable;

    public void Sample(float t, out float a, out float l, out float c, out float w)
    {
        a = l = c = w = 0f;
        if (arm == null || arm.Length == 0) return;
        float f = Mathf.Clamp(t / Step, 0f, arm.Length - 1);
        int i = Mathf.Min((int)f, arm.Length - 1);
        int j = Mathf.Min(i + 1, arm.Length - 1);
        float k = f - i;
        a = Mathf.Lerp(arm[i], arm[j], k);
        l = Mathf.Lerp(lean[i], lean[j], k);
        c = Mathf.Lerp(crouch[i], crouch[j], k);
        w = Mathf.Lerp(twist[i], twist[j], k);
    }
}

public static class GrabIKPredictor
{
    // Frames the real routine needs to notice the lean has settled / the hand has arrived
    const int DecisionFrames = 2;

    public static GrabIKPrediction Predict(
        GrabIKTimings tm, GrabIKSpineSettings sp, GrabIKCrouchSettings cr, GrabIKTwistSettings tw,
        bool hasLean, bool hasTwist, float requestedLean, float crouchDepth,
        bool extraLean, bool reachable, float fps)
    {
        var p = new GrabIKPrediction();
        float frame = 1f / Mathf.Max(1f, fps);

        float dur = Mathf.Max(0.01f, tm.reachDuration);
        float lf = Mathf.Clamp(tm.leanFirstFraction, 0.1f, 0.9f);
        float settle = Mathf.Clamp(tm.maxReachSettleTime, 0f, 0.5f);
        float crouchTime = Mathf.Max(0.01f, tm.crouchDuration);
        float blend = Mathf.Max(0.01f, tm.ikBlendOutDuration);
        float maxW = Mathf.Clamp01(sp.maxWeight);
        float crouchMax = Mathf.Max(0.001f, cr.maxDepth);

        p.hasLean = hasLean;
        p.requestedLean = hasLean ? requestedLean : 0f;
        p.extraLean = hasLean && extraLean;
        p.crouchDepth = crouchDepth;
        p.crouchNeeded = crouchDepth > 0f;
        p.unreachable = !reachable;
        p.reachEnd = dur;

        // --- Lean timing ---------------------------------------------------------------
        p.leanEnd = hasLean ? dur * lf : 0f;
        float decide = p.leanEnd + DecisionFrames * frame;
        float extraTime = p.extraLean ? Mathf.Max(0f, maxW - p.requestedLean) * lf : 0f;
        p.finalLean = p.extraLean ? Mathf.Max(maxW, p.requestedLean) : p.requestedLean;
        p.extraLeanStart = p.extraLean ? decide : -1f;
        p.leanSettled = hasLean ? (p.extraLean ? decide + extraTime + DecisionFrames * frame : decide) : 0f;

        // --- Crouch authorisation ------------------------------------------------------
        float c = Mathf.Clamp01(tm.crouchStartLeanCompletion);
        float auth;
        if (!hasLean) auth = frame;
        else if (c > 0.999f) auth = p.leanSettled;                 // waits for the lean to settle
        else auth = Mathf.Min(InverseSmoothStep(c) * p.leanEnd, p.leanSettled);
        auth = Mathf.Max(auth, frame);

        p.crouchStart = p.crouchNeeded ? auth : -1f;
        p.crouchEnd = p.crouchNeeded ? auth + crouchTime : -1f;

        // --- Contact time (loop exit conditions of ReachRoutine) -----------------------
        float need = dur;
        if (p.crouchNeeded) need = Mathf.Max(need, Mathf.Max(p.crouchEnd, p.leanSettled));
        float cap = dur + settle + (p.crouchNeeded ? crouchTime : 0f);
        float contact = need + 2f * frame;
        if (!reachable) contact = cap;                              // never gets within tolerance
        if (contact >= cap) { contact = cap; p.capped = true; }
        p.contact = contact + frame;                                // one yield before onContact
        p.blendEnd = p.contact + blend;

        // --- Simulate every channel ----------------------------------------------------
        int n = Mathf.CeilToInt((p.blendEnd + 0.15f) / GrabIKPrediction.Step) + 1;
        p.arm = new float[n]; p.lean = new float[n]; p.crouch = new float[n]; p.twist = new float[n];

        void EvalReach(float t, out float armW, out float leanW, out float depth)
        {
            float progress = Mathf.Clamp01(t / dur);
            armW = progress >= 1f ? 1f : Mathf.Clamp01(tm.reachCurve.Evaluate(progress));
            float leanProg = Mathf.Clamp01(progress / lf);
            float req = p.requestedLean;
            if (p.extraLean && t > decide) req = Mathf.Min(maxW, p.requestedLean + (t - decide) / lf);
            leanW = hasLean ? req * Mathf.SmoothStep(0f, 1f, leanProg) : 0f;
            depth = 0f;
            if (p.crouchNeeded && t >= auth)
                depth = crouchDepth * Mathf.Clamp01(tm.crouchCurve.Evaluate(Mathf.Clamp01((t - auth) / crouchTime)));
        }

        EvalReach(p.contact, out _, out float leanC, out float depthC);

        float twistW = 0f;
        float twistMax = hasTwist ? Mathf.Clamp01(tw.maxWeight) : 0f;
        for (int i = 0; i < n; i++)
        {
            float t = i * GrabIKPrediction.Step;
            float a, l, d;
            if (t <= p.contact) EvalReach(t, out a, out l, out d);
            else if (t <= p.blendEnd)
            {
                float s = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((t - p.contact) / blend));
                a = 1f - s; l = leanC * (1f - s); d = depthC * (1f - s);
            }
            else { a = 0f; l = 0f; d = 0f; twistW = 0f; }

            float leanN = maxW > 0.001f ? l / maxW : 0f;
            float crN = d / crouchMax;
            float demand = Mathf.Clamp01(Mathf.Max(leanN, crN)) * twistMax;
            if (t <= p.blendEnd) twistW = Mathf.MoveTowards(twistW, demand, tm.twistResponseSpeed * GrabIKPrediction.Step);

            p.arm[i] = a; p.lean[i] = l; p.crouch[i] = d; p.twist[i] = twistW;
        }
        return p;
    }

    static float InverseSmoothStep(float y)
    {
        float lo = 0f, hi = 1f;
        for (int i = 0; i < 24; i++)
        {
            float mid = (lo + hi) * 0.5f;
            if (Mathf.SmoothStep(0f, 1f, mid) < y) lo = mid; else hi = mid;
        }
        return (lo + hi) * 0.5f;
    }
}
