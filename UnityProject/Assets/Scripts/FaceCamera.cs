using UnityEngine;

/// <summary>
/// Smoothly rotates this object to face the camera in LateUpdate.
/// </summary>
public class FaceCamera : MonoBehaviour
{
    [Tooltip("Camera to face. Uses Camera.main when unassigned.")]
    [SerializeField] private Camera _targetCamera;

    [Tooltip("Higher values reach the target rotation faster; 0 snaps immediately.")]
    [SerializeField, Min(0f)] private float _damping = 8f;

    [Tooltip("Keep the object upright by rotating only around the world Y axis.")]
    [SerializeField] private bool _yAxisOnly = false;

    [Tooltip("Face away from the camera so world-space UI/text (+Z forward) isn't mirrored.")]
    [SerializeField] private bool _flipForward = false;

    [Tooltip("Snap immediately to the camera direction when enabled.")]
    [SerializeField] private bool _snapOnEnable = true;

    private void OnEnable()
    {
        if (_snapOnEnable)
            UpdateRotation(instant: true);
    }

    private void LateUpdate()
    {
        UpdateRotation(instant: _damping <= 0f);
    }

    private void UpdateRotation(bool instant)
    {
        Camera cam = _targetCamera != null ? _targetCamera : Camera.main;
        if (cam == null) return;

        Vector3 direction = _flipForward
            ? transform.position - cam.transform.position
            : cam.transform.position - transform.position;

        if (_yAxisOnly)
            direction.y = 0f;

        if (direction.sqrMagnitude < 1e-6f) return;

        Vector3 up = _yAxisOnly ? Vector3.up : cam.transform.up;
        Quaternion targetRotation = Quaternion.LookRotation(direction.normalized, up);

        if (instant)
        {
            transform.rotation = targetRotation;
            return;
        }

        float t = 1f - Mathf.Exp(-_damping * Time.deltaTime);
        transform.rotation = Quaternion.Slerp(transform.rotation, targetRotation, t);
    }
}
