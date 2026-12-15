using UnityEngine;

public class DisableWhenParented : MonoBehaviour
{
    [SerializeField] GameObject ObjToDisable;
    [SerializeField] string nameOfParent = "HoldSpot";

    private void Update()
    {
        if (transform.parent != null && transform.parent.name == nameOfParent)
        {
            if (ObjToDisable.activeSelf) ObjToDisable.SetActive(false);
        }
        else
        {
            if (!ObjToDisable.activeSelf) ObjToDisable.SetActive(true);
        }
    }
}
