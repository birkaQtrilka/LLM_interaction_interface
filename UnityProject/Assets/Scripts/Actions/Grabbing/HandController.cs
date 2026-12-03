using System;
using System.Collections;
using UnityEngine;

public enum HandState { Empty, Grabbing, Holding, Releasing }

public class HandController : MonoBehaviour
{
    [SerializeField] Animator anim;
    [SerializeField] string armLayerName = "RightArm";
    [SerializeField] GrabIK ik;
    [Tooltip("Child of the right hand bone")]
    [SerializeField] Transform holdPoint;
    [SerializeField] AnimationClip grabPh, holdPh, releasePh;
    [Tooltip("Seconds a grabbed item takes to slide from where the hand touched it into its held pose")]
    [SerializeField] float slideIntoHandTime = 0.4f;

    [Header("Debug")]
    [Tooltip("Continuously re-applies GrabProfile offsets in LateUpdate.")]
    [SerializeField] private bool liveTweakOffset = false;

    GrabClipSwapper swapper;
    int armLayer;

    public HandState State { get; private set; }
    public GrabbableItem Held { get; private set; }
    public GrabIK IK => ik;

    void Awake()
    {
        swapper = new GrabClipSwapper(anim, grabPh, holdPh, releasePh);
        armLayer = anim.GetLayerIndex(armLayerName);
    }

    private void LateUpdate()
    {
        if (State != HandState.Holding || Held == null) return;

        if (liveTweakOffset || Held.liveTweakGrabPoint)
        {
            ApplyHeldPose(Held);
        }
    }

    [ContextMenu("Log current clips")]
    public void LogClips() => swapper?.LogState(armLayer);

    public IEnumerator Grab(GrabbableItem item, Action onGrabbed = null)
    {
        if (item == null || item.profile == null)
            throw new ArgumentException("Item is null or has no GrabProfile.", nameof(item));

        if (State != HandState.Empty)
        {
            string holdingInfo = Held != null ? $" (currently holding {Held.name})" : "";
            throw new InvalidOperationException($"Hand is busy ({State}{holdingInfo}), cannot grab {item.name}.");
        }

        if (anim == null || swapper == null)
            throw new InvalidOperationException($"Misconfigured: {name} has no Animator.");

        GrabProfile p = item.profile;
        if (p.useIK && ik == null)
            throw new InvalidOperationException($"Misconfigured: {name} has no GrabIK assigned.");

        State = HandState.Grabbing;
        swapper.Apply(p);
        anim.ResetTrigger("Grab");
        anim.SetTrigger("Grab");

        void contact()
        {
            if (item == null) return;
            if (item.Holder != null) item.Holder.ForceRelease();
            Attach(item, slide: true);
            onGrabbed?.Invoke();
        }

        if (p.useIK) yield return ik.ReachRoutine(() => new Pos(item.GripTarget), p, contact);
        else yield return new WaitForSeconds(1.5f);

        if (item == null)
        {
            ForceRelease();
            throw new InvalidOperationException("Target item no longer exists.");
        }

        if (Held != item) contact();
        State = HandState.Holding;
    }

    public IEnumerator ReleaseAt(Transform target, Action<Transform> onReleased = null)
    {
        if (State != HandState.Holding || Held == null)
            throw new InvalidOperationException($"Hand is not holding anything (state: {State}).");

        if (anim == null)
            throw new InvalidOperationException($"Misconfigured: {name} has no Animator.");

        GrabProfile p = Held.profile;
        if (target != null && p != null && p.useIK && ik == null)
            throw new InvalidOperationException($"Misconfigured: {name} has no GrabIK assigned.");

        State = HandState.Releasing;

        void contact()
        {
            if (Held == null) return;
            Transform tr = Detach();
            anim.ResetTrigger("Release");
            anim.SetTrigger("Release");
            onReleased?.Invoke(tr);
        }

        if (target != null && p != null && p.useIK)
            yield return ik.ReachRoutine(() => new Pos(target), p, contact);
        if (Held != null) contact();

        float until = Time.time + 2f;
        while (Time.time < until && !anim.GetCurrentAnimatorStateInfo(armLayer).IsName("Empty"))
            yield return null;

        State = HandState.Empty;
    }

    public void AttachInstant(GrabbableItem item)
    {
        if (State != HandState.Empty) return;
        swapper.Apply(item.profile);
        Attach(item);
        anim.Play("Hold", armLayer, 0f);
        State = HandState.Holding;
    }

    public void ForceRelease()
    {
        Detach();

        AnimatorStateInfo s = anim.GetCurrentAnimatorStateInfo(armLayer);
        if (s.IsName("Hold") || s.IsName("Grab") || s.IsName("Release"))
            anim.Play("Empty", armLayer, 0f);

        State = HandState.Empty;
    }

    void Attach(GrabbableItem item, bool slide = false)
    {
        Held = item;
        item.Holder = this;
        item.SetHeld(true);

        Transform tr = item.transform;
        tr.SetParent(holdPoint, true);
        if (slide) StartCoroutine(SlideIntoHand(item));
        else ApplyHeldPose(item);

        anim.SetBool("Holding", true);
    }

    // Moves the item to its held pose over a short time, so it does not jump when the hand touches it
    IEnumerator SlideIntoHand(GrabbableItem item)
    {
        Transform tr = item.transform;
        Vector3 startPos = tr.localPosition;
        Quaternion startRot = tr.localRotation;
        ApplyHeldPose(item); // only to read the end pose, it is undone below in the same frame
        Vector3 endPos = tr.localPosition;
        Quaternion endRot = tr.localRotation;

        // Local to the hold point, so the item follows the hand while it slides
        for (float t = 0f; t < 1f; t += Time.deltaTime / Mathf.Max(0.01f, slideIntoHandTime))
        {
            if (Held != item) yield break; // released or given away meanwhile
            float k = Mathf.SmoothStep(0f, 1f, t);
            tr.localPosition = Vector3.Lerp(startPos, endPos, k);
            tr.localRotation = Quaternion.Slerp(startRot, endRot, k);
            yield return null;
        }
        if (Held == item) ApplyHeldPose(item);
    }

    public void ApplyHeldPose(GrabbableItem item)
    {
        if (item == null || item.profile == null || item.GripTarget == null) return;

        GrabProfile p = item.profile;
        Transform tr = item.transform;

        Matrix4x4 offset = PoseUtil.Local(p.handOffsetPosition, p.handOffsetEuler);
        Matrix4x4 gripInItem = PoseUtil.Pose(tr).inverse * PoseUtil.Pose(item.GripTarget);
        Matrix4x4 itemPose = PoseUtil.Pose(holdPoint) * offset.inverse * gripInItem.inverse;

        itemPose.ApplyTo(tr);
    }

    Transform Detach()
    {
        if (Held == null) return null;
        Transform tr = Held.transform;
        tr.SetParent(null);
        Held.SetHeld(false);
        Held.Holder = null;
        Held = null;
        anim.SetBool("Holding", false);
        return tr;
    }
}