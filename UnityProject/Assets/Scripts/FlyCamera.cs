using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

public class FlyCamera : MonoBehaviour
{
    [SerializeField] float moveSpeed = 8f;
    [SerializeField] float lookSensitivity = 0.15f;

    // Seconds of glide after the move keys are released. 0 stops at once
    [SerializeField] float moveMomentum = 0.12f;

    [Header("Vertical Movement")]
    [SerializeField] bool enableVerticalMovement = false;
    [SerializeField] bool lockHeight = false;
    [SerializeField] float height = 1.0f;

    [Header("Boundaries")]
    [SerializeField] BoxCollider boundary;

    float yaw;
    float pitch;
    bool looking;
    Vector3 velocity;

    void Start()
    {
        Vector3 euler = transform.eulerAngles;
        yaw = euler.y;
        pitch = euler.x;
        if (pitch > 180f) pitch -= 360f;

        if (boundary != null)
        {
            transform.position = ClampToBounds(transform.position);
        }
    }

    void Update()
    {
        Mouse mouse = Mouse.current;
        Keyboard keyboard = Keyboard.current;
        if (mouse == null || keyboard == null) return;

        bool inputFocused = IsTextInputFocused();

        if (mouse.leftButton.wasPressedThisFrame)
        {
            looking = !PointerOverUi() && !inputFocused;
        }

        if (mouse.leftButton.wasReleasedThisFrame)
        {
            looking = false;
        }

        if (inputFocused)
        {
            looking = false;
            velocity = Vector3.zero;
            return;
        }

        if (looking)
        {
            Vector2 delta = mouse.delta.ReadValue();
            yaw += delta.x * lookSensitivity;
            pitch -= delta.y * lookSensitivity;
            pitch = Mathf.Clamp(pitch, -89f, 89f);
            transform.rotation = Quaternion.Euler(pitch, yaw, 0f);
        }

        Vector3 wish = Vector3.zero;

        if (keyboard.wKey.isPressed) wish += Vector3.forward;
        if (keyboard.sKey.isPressed) wish += Vector3.back;
        if (keyboard.aKey.isPressed) wish += Vector3.left;
        if (keyboard.dKey.isPressed) wish += Vector3.right;

        // Optional vertical movement: E up, Q down.
        if (enableVerticalMovement)
        {
            if (keyboard.eKey.isPressed) wish += Vector3.up;
            if (keyboard.qKey.isPressed) wish += Vector3.down;
        }

        if (wish.sqrMagnitude > 1f) wish.Normalize();
        wish *= moveSpeed;

        float blend = moveMomentum <= 0f
            ? 1f
            : 1f - Mathf.Exp(-Time.deltaTime / moveMomentum);

        velocity = Vector3.Lerp(velocity, wish, blend);

        if (velocity.sqrMagnitude < 0.0001f) return;

        transform.Translate(velocity * Time.deltaTime, Space.Self);

        if (lockHeight)
        {
            Vector3 pos = transform.position;
            pos.y = height;
            transform.position = pos;
        }

        if (boundary != null)
        {
            transform.position = ClampToBounds(transform.position);
        }
    }

    Vector3 ClampToBounds(Vector3 worldPos)
    {
        Vector3 localPos = boundary.transform.InverseTransformPoint(worldPos);
        Vector3 halfSize = boundary.size * 0.5f;
        Vector3 min = boundary.center - halfSize;
        Vector3 max = boundary.center + halfSize;

        localPos.x = Mathf.Clamp(localPos.x, min.x, max.x);
        localPos.y = Mathf.Clamp(localPos.y, min.y, max.y);
        localPos.z = Mathf.Clamp(localPos.z, min.z, max.z);

        return boundary.transform.TransformPoint(localPos);
    }

    static bool IsTextInputFocused()
    {
        EventSystem eventSystem = EventSystem.current;
        if (eventSystem == null || eventSystem.currentSelectedGameObject == null) return false;

        GameObject selected = eventSystem.currentSelectedGameObject;
        if (selected.TryGetComponent(out TMP_InputField tmpInput) && tmpInput.isFocused)
            return true;
        if (selected.TryGetComponent(out InputField legacyInput) && legacyInput.isFocused)
            return true;

        return false;
    }

    static bool PointerOverUi()
    {
        EventSystem eventSystem = EventSystem.current;
        return eventSystem != null &&
               eventSystem.IsPointerOverGameObject();
    }
}