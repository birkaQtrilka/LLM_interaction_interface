using TMPro;
using UnityEngine;

public class ItemNameTag : MonoBehaviour
{
    [SerializeField] TextMeshPro nameTag;
    // Seconds to fade alpha between 0 and 1. 0 switches immediately
    [SerializeField] float blendDuration = 0.5f;

    Camera mainCamera;
    float currentAlpha;
    float targetAlpha;

    void Awake()
    {
        if (nameTag == null)
        {
            nameTag = GetComponentInChildren<TextMeshPro>(true);
        }

        mainCamera = Camera.main;
        currentAlpha = 0f;
        targetAlpha = 0f;
        ApplyAlpha(0f);
    }

    void Update()
    {
        if (nameTag == null || Mathf.Approximately(currentAlpha, targetAlpha)) return;

        currentAlpha = blendDuration <= 0f
            ? targetAlpha
            : Mathf.MoveTowards(currentAlpha, targetAlpha, Time.deltaTime / blendDuration);

        ApplyAlpha(currentAlpha);
    }

    public void SetTagActive(bool active)
    {
        targetAlpha = active ? 1f : 0f;

        if (nameTag == null) return;

        if (blendDuration <= 0f)
        {
            currentAlpha = targetAlpha;
            ApplyAlpha(currentAlpha);
        }
        else if (active && nameTag.gameObject != gameObject && !nameTag.gameObject.activeSelf)
        {
            // Activate with alpha at 0 first so it never flashes at full opacity
            nameTag.gameObject.SetActive(true);
            ApplyAlpha(currentAlpha);
        }
    }

    void ApplyAlpha(float alpha)
    {
        if (nameTag == null) return;

        if (alpha <= 0f && targetAlpha <= 0f)
        {
            nameTag.alpha = 0f;
            if (nameTag.gameObject != gameObject && nameTag.gameObject.activeSelf)
            {
                nameTag.gameObject.SetActive(false);
            }
            return;
        }

        if (nameTag.gameObject != gameObject && !nameTag.gameObject.activeSelf)
        {
            nameTag.gameObject.SetActive(true);
        }

        nameTag.alpha = alpha;
    }
}