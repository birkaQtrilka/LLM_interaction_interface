using UnityEngine;

/// <summary>
/// Goes on a STATIC sibling of the door leaf (not on the leaf itself), with a BoxCollider set to Trigger.
/// Keeping it separate means the trigger doesn't swing with the door and trigger messages
/// don't get mixed up with the leaf's Rigidbody.
/// </summary>
[RequireComponent(typeof(Collider), typeof(Rigidbody))]
public class DoorSensor : MonoBehaviour
{
    [SerializeField] private DoorLeaf door;

    private void Reset()
    {
        GetComponent<Collider>().isTrigger = true;
        SetupBody();
    }

    private void Awake() => SetupBody();

    // Trigger events only fire if one side has a Rigidbody. A kinematic one here guarantees that,
    // even if the NPC itself has none.
    private void SetupBody()
    {
        var rb = GetComponent<Rigidbody>();
        rb.isKinematic = true;
        rb.useGravity = false;
        rb.sleepThreshold = 0f;
    }

    private void OnTriggerEnter(Collider other) => Try(other);
    private void OnTriggerStay(Collider other) => Try(other);

    private void Try(Collider other)
    {
        if (door == null) return;
        var hand = other.GetComponentInParent<DoorHandController>();
        if (hand != null) hand.TryPush(door);
    }
}
