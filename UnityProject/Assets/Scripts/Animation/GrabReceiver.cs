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

    void OnAnimatorMove()
    {
        transform.parent.rotation *= anim.deltaRotation;
        //transform.position += anim.deltaPosition; // remove this line for a fully in-place turn
    }


}
