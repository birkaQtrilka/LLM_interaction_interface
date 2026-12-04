using UnityEngine;

// While the player types, the NPC they look at nods now and then, as if listening to them speak
// Plays straight on the head layer, not through the AnimationLibrary, so it never shows in the history
// and never starts a scenario check
public class ListenWhileTyping : MonoBehaviour
{
    [SerializeField] AgentSystem system;
    // Head layer states to pick from. head_shake is left out because it reads as "no"
    [SerializeField] string[] listenStates = { "nod", "tilt" };
    // Random wait before each head move, so it does not look like a loop
    [SerializeField] float minGap = 2.5f;
    [SerializeField] float maxGap = 5f;

    LookCast look;
    float timer;

    void Start()
    {
        // Same lookup as ChatManager, the look lives on the player camera
        look = Camera.main != null ? Camera.main.GetComponent<LookCast>() : null;
        if (system == null || system.chatManager == null || look == null)
        {
            Debug.LogError("ListenWhileTyping needs an AgentSystem with a ChatManager and a LookCast on the main camera");
            enabled = false;
        }
    }

    void Update()
    {
        // Busy NPCs are acting on a reply, a listening nod would cut into it
        if (!system.chatManager.IsTyping || !system.IsSettled)
        {
            // So the first nod comes a little after typing starts, not on the first key
            timer = Random.Range(minGap, maxGap);
            return;
        }

        NPC listener = look.LookedAt;
        if (listener == null) return;

        timer -= Time.deltaTime;
        if (timer > 0f) return;
        timer = Random.Range(minGap, maxGap);

        // Only from the empty head state, so a gesture from the last line is never cut off
        int head = (int)NPC_AnimLayer.Head;
        if (listener.Anim.IsInTransition(head) || !listener.Anim.GetCurrentAnimatorStateInfo(head).IsName("Empty")) return;

        // Same call as NodGesture. The state goes back to Empty on its own
        listener.Anim.Play(listenStates[Random.Range(0, listenStates.Length)], head);
    }
}
