using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Animations.Rigging;
#if UNITY_EDITOR
using UnityEditor;
#endif

/// <summary>
/// Add next to GrabIK. Works in edit mode (drag the Preview Target around) and in play mode
/// (follows the real reach and records live traces for the Tuner window).
/// </summary>
[ExecuteAlways, DefaultExecutionOrder(100)]
public class GrabIKDebugger : MonoBehaviour
{
    [Header("References")]
    public GrabIK grab;
    [Tooltip("Edit-mode stand-in for the grab target: place it where the HAND BONE should end up (item position minus hold offset). In play mode the real posture target is used while reaching.")]
    public Transform previewTarget;

    [Header("Draw")]
    public bool alwaysDraw = true;
    public bool showReachZones = true, showPath = true, showLean = true, showCrouch = true, showTwist = true, showLabels = true;

    [Header("Edit-mode assumptions")]
    [Tooltip("How far the shoulder moves at FULL lean weight, in hint-anchor space (x right, y up, z forward). Read the real value in play mode (see 'Measured' in the Tuner) and type it here so edit-mode predictions match.")]
    public Vector3 leanShoulderShift = new Vector3(0f, -0.1f, 0.15f);
    [Range(15, 240)] public float assumedFps = 60f;

    [Header("Timeline cursor")]
    [Min(0f)] public float scrubTime = 0.3f;
    [Tooltip("In play mode, the cursor follows the real reach")]
    public bool followLive = true;

    public struct TraceSample { public float t, arm, lean, crouch, twist; }
    public readonly List<TraceSample> Trace = new List<TraceSample>();

    // Results of the last Recompute()
    public GrabIKPrediction Prediction { get; private set; }
    public Vector3 RestShoulder { get; private set; }
    public Vector3 Target { get; private set; }
    public Vector3 LeanShoulder { get; private set; }
    public float Distance { get; private set; }
    public string Zone { get; private set; }

    bool wasReaching, hasRest;
    float bestLean;
    Vector3 bestShift;

    public bool Live => Application.isPlaying && grab != null && grab.IsReaching;
    Transform Anchor => grab.CrouchSettings.hintAnchor != null ? grab.CrouchSettings.hintAnchor : grab.transform.root;

    void LateUpdate()
    {
        if (!Application.isPlaying || grab == null) return;
        bool r = grab.IsReaching;

        if (!r && grab.UpperArm != null)
        {
            RestShoulder = grab.UpperArm.position;
            hasRest = true;
        }

        if (r && !wasReaching)
        {
            Trace.Clear();
            bestLean = 0f;
        }

        if (r)
        {
            Trace.Add(new TraceSample
            {
                t = grab.ReachTime,
                arm = grab.ArmWeight,
                lean = grab.LeanWeight,
                crouch = grab.AppliedCrouchDepth,
                twist = grab.TwistWeight
            });

            float maxW = grab.SpineSettings.maxWeight;
            float k = maxW > 0.001f ? grab.LeanWeight / maxW : 0f;
            if (k > 0.3f && grab.LeanWeight >= bestLean)
            {
                bestLean = grab.LeanWeight;
                Vector3 shift = Anchor.InverseTransformDirection(grab.SampledLeanShoulder - RestShoulder);
                bestShift = shift / k;
            }
        }

        if (!r && wasReaching)
        {
            if (bestLean > 0f)
                Debug.Log($"LeanShoulderShift: {bestShift.ToString("F3")}  (peak lean {bestLean:0.00} / {grab.SpineSettings.maxWeight:0.00})", this);
            else
                Debug.Log("LeanShoulderShift: lean stayed <= 30% of maxWeight during this reach.", this);
        }

        wasReaching = r;
    }

    /// <summary>Re-runs the prediction for the current target. Returns false if the setup is incomplete.</summary>
    public bool Recompute()
    {
        Prediction = null;
        if (grab == null || grab.UpperArm == null || grab.Timings == null) return false;

        bool live = Live;
        Vector3 target;
        if (live) target = grab.PostureTarget;
        else if (previewTarget != null) target = previewTarget.position;
        else return false;

        if (!live || !hasRest) { RestShoulder = grab.UpperArm.position; hasRest = true; }
        Vector3 rest = RestShoulder;

        var sp = grab.SpineSettings; var cr = grab.CrouchSettings; var tw = grab.TwistSettings;
        Transform anchor = Anchor;
        bool hasLean = grab.HasLean;

        float req = hasLean ? grab.PreviewLeanWeight(target) : 0f;
        Vector3 shift = anchor.TransformDirection(leanShoulderShift);
        float k = sp.maxWeight > 0.001f ? req / sp.maxWeight : 0f;

        Vector3 leanShoulder = live ? grab.SampledLeanShoulder : rest + shift * k;
        bool extra = live ? grab.ExtraLeanRequired
                          : hasLean && Vector3.Distance(leanShoulder, target) > grab.EffectiveArmLength + sp.reachTolerance;
        if (!live && extra) leanShoulder = rest + shift;          // extra lean pushes towards max weight
        LeanShoulder = leanShoulder;

        float depth = 0f;
        if (grab.MaxCrouchDepth > 0f)
        {
            float reach = grab.EffectiveArmLength;
            float needed = GrabIK.ResidualCrouchDepth(leanShoulder, target, reach);
            depth = needed < Mathf.Max(0f, cr.minDepth) ? 0f : Mathf.Min(needed, Mathf.Max(0f, cr.maxDepth));
        }
        if (live && grab.CrouchTargetDepth > 0f) depth = grab.CrouchTargetDepth;

        Vector3 d = target - rest;
        float dy = d.y;
        if (dy < 0f) dy = Mathf.Min(0f, dy + grab.MaxCrouchDepth);
        float reachDist = Mathf.Sqrt(d.x * d.x + dy * dy + d.z * d.z);
        bool reachable = reachDist <= grab.MaxReachDistance;

        Target = target;
        Distance = d.magnitude;
        float comfy = grab.EffectiveArmLength * sp.startRatio;
        if (!reachable) Zone = "UNREACHABLE";
        else if (depth > 0f) Zone = extra ? "Lean+ and Crouch" : "Lean and Crouch";
        else if (extra) Zone = "Lean+ (extra)";
        else if (Distance > comfy && req > 0f) Zone = "Lean";
        else Zone = "Arm only";

        Prediction = GrabIKPredictor.Predict(grab.Timings, sp, cr, tw, hasLean, grab.HasTwistConstraint,
            req, depth, extra, reachable, assumedFps);
        return true;
    }

    /// <summary>Values at the cursor: live in play mode, predicted otherwise.</summary>
    public void ValuesAtCursor(out float t, out float arm, out float lean, out float crouchMetres, out float twist)
    {
        bool useLive = Live && followLive;
        t = useLive ? grab.ReachTime : scrubTime;
        Prediction.Sample(t, out arm, out lean, out crouchMetres, out twist);
        if (useLive)
        {
            arm = grab.ArmWeight; lean = grab.LeanWeight;
            crouchMetres = grab.AppliedCrouchDepth; twist = grab.TwistWeight;
        }
    }

#if UNITY_EDITOR
    static readonly Color cComfort = new Color(0.2f, 1f, 1f), cArm = new Color(1f, 0.3f, 0.3f),
        cFullLean = new Color(1f, 0.6f, 0.1f), cMax = new Color(1f, 0.95f, 0.2f), cClamp = new Color(1f, 0.3f, 1f),
        cLean = new Color(0.4f, 1f, 0.4f), cCrouch = new Color(1f, 0.6f, 0.2f), cTwist = new Color(0.8f, 0.5f, 1f);

    void OnDrawGizmos()
    {
        if (!alwaysDraw || !Selection.Contains(gameObject)) return;
        if (!Recompute()) return;
        Draw();
    }

    static void Label(Vector3 pos, string text, Color col)
    {
        var s = new GUIStyle(EditorStyles.boldLabel);
        s.normal.textColor = col;
        Handles.Label(pos, text, s);
    }

    void Ring(Vector3 c, float r, Color col, string text, int idx)
    {
        if (r <= 0.001f) return;
        Transform a = Anchor;
        col.a = 0.9f;
        Handles.color = col;
        Handles.DrawWireDisc(c, Vector3.up, r);
        Handles.DrawWireDisc(c, a.right, r);
        Handles.DrawWireDisc(c, a.forward, r);
        if (showLabels)
        {
            Vector3 dir = Quaternion.AngleAxis(-25f * idx, Vector3.up) * a.right;
            Label(c + dir * r + Vector3.up * 0.02f * idx, $"{text} {r:0.00}m", col);
        }
    }

    void Draw()
    {
        var g = grab; var sp = g.SpineSettings; var cr = g.CrouchSettings; var tw = g.TwistSettings;
        var p = Prediction;
        Transform anchor = Anchor;
        Vector3 shoulder = RestShoulder, target = Target;
        float eff = g.EffectiveArmLength;

        ValuesAtCursor(out float tView, out float armW, out float leanW, out float depthNow, out float twistW);

        // ---------------------------------------------------------------- reach zones
        if (showReachZones)
        {
            Ring(shoulder, eff * sp.startRatio, cComfort, "lean starts", 0);
            Ring(shoulder, eff, cArm, "arm reach", 1);
            if (g.HasLean) Ring(shoulder, eff + Mathf.Max(0f, sp.reachBonus), cFullLean, "full lean", 2);
            if (g.MaxCrouchDepth > 0f)
            {
                Vector3 low = shoulder + Vector3.down * g.MaxCrouchDepth;
                Handles.color = new Color(cMax.r, cMax.g, cMax.b, 0.35f);
                Handles.DrawWireDisc(low, anchor.right, g.MaxReachDistance);
                Handles.DrawWireDisc(low, anchor.forward, g.MaxReachDistance);
                if (showLabels) Label(low + anchor.right * g.MaxReachDistance, $"max reach crouched {g.MaxReachDistance:0.00}m", cMax);
            }
            Ring(shoulder, g.MaxReachDistance, cMax, "max reach", 3);
            Ring(shoulder, g.ChainLength * g.MaxArmStretch, cClamp, "IK clamp", 4);
        }

        // ---------------------------------------------------------------- target + line
        Color zoneCol = p.unreachable ? Color.red : p.crouchNeeded ? cCrouch : p.requestedLean > 0f ? cLean : Color.white;
        Gizmos.color = zoneCol;
        Gizmos.DrawWireSphere(target, 0.04f);
        Gizmos.DrawLine(shoulder, target);

        if (showLabels)
        {
            string s = $"{Zone}\nd {Distance:0.00}m  lean {p.requestedLean * 100f:0}%{(p.extraLean ? " (+extra to " + p.finalLean * 100f + "%)" : "")}\n" +
                       $"crouch {p.crouchDepth * 100f:0}cm\ncontact {p.contact:0.00}s";
            Label(target + Vector3.up * 0.12f, s, zoneCol);
        }

        // ---------------------------------------------------------------- hand path with easing ticks
        if (showPath && !Live && g.hand != null)
        {
            Vector3 start = g.hand.position;
            Gizmos.color = new Color(1f, 1f, 1f, 0.6f);
            Vector3 prev = start;
            for (int i = 1; i <= 10; i++)
            {
                float u = i / 10f;
                float e = Mathf.Clamp01(g.Timings.reachCurve.Evaluate(u));
                Vector3 pt = Vector3.Lerp(start, target, e);
                Gizmos.DrawLine(prev, pt);
                Gizmos.DrawSphere(pt, 0.008f);       // equal TIME steps, so spacing shows the easing
                prev = pt;
            }
        }

        // ---------------------------------------------------------------- lean / spine
        if (showLean && g.HasLean)
        {
            Vector3 aim = g.PreviewSpineAim(target, out Vector3 neutral);
            foreach (var link in sp.chain)
            {
                if (link == null || !link.IsValid) continue;
                Vector3 bp = link.Bone.position;
                Handles.color = new Color(cLean.r, cLean.g, cLean.b, Mathf.Clamp01(0.25f + leanW * 1.5f * link.weightScale));
                Handles.DrawLine(bp, bp + aim * 0.4f);
                Handles.DrawWireDisc(bp, aim, 0.02f);
                Handles.color = new Color(1f, 1f, 1f, 0.25f);
                Handles.DrawLine(bp, bp + neutral * 0.4f);
            }
            Transform top = null;
            for (int i = sp.chain.Length - 1; i >= 0 && top == null; i--)
                if (sp.chain[i] != null && sp.chain[i].IsValid) top = sp.chain[i].Bone;
            if (top != null)
            {
                float ang = Vector3.Angle(neutral, aim);
                Vector3 axis = Vector3.Cross(neutral, aim);
                if (axis.sqrMagnitude > 1e-6f)
                {
                    Handles.color = new Color(cLean.r, cLean.g, cLean.b, 0.15f);
                    Handles.DrawSolidArc(top.position, axis, neutral, ang, 0.3f);
                }
                if (showLabels)
                    Label(top.position + aim * 0.45f,
                        $"lean aim {ang:0}° (cap {sp.maxForwardAngle:0}°)\nweight {leanW:0.00} / {sp.maxWeight:0.00}", cLean);
            }
        }

        // ---------------------------------------------------------------- crouch
        if (showCrouch && g.Hips != null && g.MaxCrouchDepth > 0f)
        {
            Vector3 top = g.Hips.position + anchor.right * 0.5f;
            Vector3 bottom = top + Vector3.down * cr.maxDepth;
            Handles.color = cCrouch;
            Handles.DrawLine(top, bottom);
            Handles.DrawLine(top + anchor.forward * -0.05f, top + anchor.forward * 0.05f);
            Handles.DrawLine(bottom + anchor.forward * -0.05f, bottom + anchor.forward * 0.05f);
            Vector3 minTick = top + Vector3.down * cr.minDepth;
            Handles.DrawLine(minTick + anchor.forward * -0.03f, minTick + anchor.forward * 0.03f);
            Handles.color = new Color(cCrouch.r, cCrouch.g, cCrouch.b, 0.35f);
            Handles.DrawSolidDisc(top + Vector3.down * p.crouchDepth, anchor.forward, 0.03f);   // required depth
            Handles.color = Color.white;
            Handles.DrawSolidDisc(top + Vector3.down * depthNow, anchor.forward, 0.025f);      // depth at cursor
            if (showLabels)
                Label(bottom + Vector3.down * 0.04f, $"crouch {depthNow * 100f:0}cm  need {p.crouchDepth * 100f:0}cm\nmin {cr.minDepth * 100f:0}  max {cr.maxDepth * 100f:0}", cCrouch);

            // The solved shoulder: reach sphere centre at the end of the lean + crouch
            Vector3 solved = (Live ? g.UpperArm.position : LeanShoulder + Vector3.down * depthNow);
            Gizmos.color = Color.white;
            Gizmos.DrawWireSphere(solved, 0.03f);
            Gizmos.DrawLine(solved, target);
            if (showLabels) Label(solved + Vector3.up * 0.05f, $"shoulder after lean+crouch → target {Vector3.Distance(solved, target):0.00}m (arm {eff:0.00})", Color.white);
        }

        // ---------------------------------------------------------------- twist
        if (showTwist && g.HasTwistConstraint)
        {
            Transform chest = tw.chestConstraint.data.constrainedObject;
            Vector3 aimAxis = ((IMultiAimConstraintData)tw.chestConstraint.data).aimAxis;
            Vector3 forward = chest.TransformDirection(aimAxis).normalized;
            Vector3 toTarget = (target - chest.position).normalized;
            Vector3 twisted = Vector3.Slerp(forward, toTarget, Mathf.Clamp01(twistW)).normalized;
            Handles.color = new Color(cTwist.r, cTwist.g, cTwist.b, 0.4f);
            Handles.DrawDottedLine(chest.position, target, 4f);
            Handles.color = new Color(1f, 1f, 1f, 0.25f);
            Handles.DrawLine(chest.position, chest.position + forward * 0.45f);
            Handles.color = cTwist;
            Handles.DrawLine(chest.position, chest.position + twisted * 0.45f);
            if (showLabels)
                Label(chest.position + twisted * 0.5f, $"twist {twistW:0.00} (max {tw.maxWeight:0.00})", cTwist);
        }

        // ---------------------------------------------------------------- cursor readout
        if (showLabels)
        {
            Vector3 hud = shoulder + Vector3.up * 0.45f - anchor.right * 0.4f;
            Label(hud, $"{(Live && followLive ? "LIVE" : "cursor")} t={tView:0.00}s   arm {armW:0.00}  lean {leanW:0.00}  crouch {depthNow * 100f:0}cm  twist {twistW:0.00}", Color.white);
        }
    }
#endif
}
