using System.Collections.Generic;
using UnityEngine;

public class ItemTagController : MonoBehaviour
{
    [SerializeField] float distance = 4f;
    // 0 uses an exact Raycast (best for small items on tables); > 0 uses a SphereCast
    [SerializeField] float radius = 0f;
    [SerializeField] LayerMask layerMask = Physics.DefaultRaycastLayers;
    [SerializeField] QueryTriggerInteraction triggerInteraction = QueryTriggerInteraction.Ignore;

    Camera eyes;
    readonly Dictionary<Collider, ItemNameTag> itemsByCollider = new Dictionary<Collider, ItemNameTag>();
    ItemNameTag currentItem;

    void Awake()
    {
        eyes = GetComponent<Camera>();
        if (eyes == null) eyes = Camera.main;
    }

    void Start()
    {
        ItemNameTag[] items = FindObjectsByType<ItemNameTag>();
        for (int i = 0; i < items.Length; i++)
        {
            ItemNameTag item = items[i];
            item.SetTagActive(false);

            // Cache every collider on the item and its children so no GetComponent is needed in Update
            Collider[] colliders = item.GetComponentsInChildren<Collider>(true);
            for (int j = 0; j < colliders.Length; j++)
            {
                itemsByCollider[colliders[j]] = item;
            }
        }
    }

    void Update()
    {
        if (eyes == null) return;

        Vector3 origin = eyes.transform.position;
        Vector3 direction = eyes.transform.forward;

        bool hitSomething = radius > 0f
            ? Physics.SphereCast(origin, radius, direction, out RaycastHit hit, distance, layerMask, triggerInteraction)
            : Physics.Raycast(origin, direction, out hit, distance, layerMask, triggerInteraction);

        ItemNameTag lookedAt = null;
        if (hitSomething)
        {
            itemsByCollider.TryGetValue(hit.collider, out lookedAt);
        }

        if (lookedAt == currentItem) return;

        if (currentItem != null)
        {
            currentItem.SetTagActive(false);
        }

        currentItem = lookedAt;

        if (currentItem != null)
        {
            currentItem.SetTagActive(true);
        }
    }

    void OnDisable()
    {
        if (currentItem != null)
        {
            currentItem.SetTagActive(false);
            currentItem = null;
        }
    }
}