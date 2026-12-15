using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.Serialization;
using static PathReachHandler;

public class ContextLibrary : MonoBehaviour
{
    [ DisplayFields("transform") ] public List<ContextItem> spots = new();
    [NoFoldout] public List<ContextItem> environment = new();
    [FormerlySerializedAs("includeChatHistory")]
    [SerializeField] bool includeHistory = true;
    [SerializeField] bool includePlayingAnimations = true;

    public List<NPC> agents = new();
    [field: SerializeField] public Transform Player { get; private set; }
    [Tooltip("How many of the newest history entries go into the NPC context. The full history is kept for the whole session")]
    [FormerlySerializedAs("maxMessageHistory")]
    public uint historyInContext = 10;
    // What happened this session, oldest first: spoken lines and finished actions, in the order they happened
    private readonly List<string> history = new();
    public IReadOnlyList<string> History => history;
    [Header("Debug Visuals")]
    public bool showGizmos = true;

    private void OnValidate()
    {
        if (Player == null)
        {
            Player = FindAnyObjectByType<Camera>()?.transform;
            // TODO: Maybe catch exception if no Camera is found
        }
    }

    // Auto-assign agents adn objects from the scene if none are assigned
    void Awake()
    {
        if(Player == null) Debug.Log("ContextLibrary Player is null");
        EnvironmentItemTag[] objs = FindObjectsByType<EnvironmentItemTag>();
        foreach (var obj in objs)
        {
            if (!environment.Any(x => x.transform == obj.transform)) environment.Add(new ContextItem { transform = obj.transform, grabbable = obj.TryGetComponent<GrabbableItem>(out _) });
        }

        if (agents.Count > 0) return;
        agents.AddRange(FindObjectsByType<NPC>());
        Debug.LogWarning(agents.Count == 0
            ? "ContextLibrary agents is empty and the scene has no NPC"
            : $"ContextLibrary agents was empty, added {agents.Count} NPC(s) from the scene");

        
    }

    private void OnDrawGizmos()
    {
        if (!showGizmos || environment == null) return;

        foreach (ContextItem item in environment)
        {
            if (item == null || item.transform == null || item.boundingBox == new Bounds()) continue;

            Gizmos.color = Color.cyan;
            Gizmos.DrawWireCube(item.boundingBox.center, item.boundingBox.size);

            Gizmos.color = Color.white;
            float n = item.neighborDistanceThreshold;
            Vector3 expandedSize = item.boundingBox.size + new Vector3(n, n, n);
            Gizmos.DrawWireCube(item.boundingBox.center, expandedSize);

            if (item.neighbors == null) continue;
            Gizmos.color = Color.yellow;
            foreach (Transform neighbor in item.neighbors)
            {
                if (neighbor != null)
                {
                    // Draw line from the center of the bounding box to the neighbor
                    Gizmos.DrawLine(item.boundingBox.center, neighbor.position);

                    // Draw a small sphere at the neighbor's pivot to easily spot it
                    Gizmos.DrawSphere(neighbor.position, 0.1f);
                }
            }
        }
    }
    // A spoken line, from the player or an NPC. speaker and addressee are agent names, or "user" for the player. Same format as the chat window
    public void AddMessageToHistory(string speaker, string addressee, string message)
    {
        AddToHistory($"{speaker} to {addressee}: {message}");
    }

    // One entry per event, written as a short sentence, for example "Nurse used MonitorLeads on Tom"
    public void AddToHistory(string entry)
    {
        history.Add(entry);
    }

    public string GetContext(ContextQuery query, List<AnimationInstance> animations)
    {
        environment.RemoveAll(i => i == null || i.transform == null);
        spots.RemoveAll(i => i == null || i.transform == null);
        agents.RemoveAll(a => a == null);

        string context = "";
        context = GetNpcContext(context);
        context += $"\nThe player/user is at {Player.position} and looking at {Player.forward}.";

        if (animations != null && animations.Count > 0 && includePlayingAnimations)
        {
            context += "\nThese are all currently playing animations:";
            foreach (var anim in animations)
            {
                context += $"\n- {anim}";
            }
        }

        if (query.getSpots) context = GetSpotsContext(context);
        if (environment.Count > 0 && query.getObjects)
        {
            context += "\nThese are the environment objects: ";
            foreach (var obj in environment)
            {
                // Hidden items, such as tools used up on the patient, are left out
                if (!obj.transform.gameObject.activeInHierarchy) continue;
                string objData = GetItemData(
                    obj,
                    new ItemDataQuery(
                        query.objectFlags.position,
                        query.objectFlags.rotation,
                        query.objectFlags.bounds,
                        query.objectFlags.neighbours,
                        query.objectFlags.description,
                        query.objectFlags.reachable
                        )
                    );
                context += $"\n  {objData}";
            }
        }

        if (history.Count > 0 && includeHistory && !query.skipHistory)
        {
            context += "\nThese are the last events, oldest first: ";
            int first = Mathf.Max(0, history.Count - (int)historyInContext);
            for (int i = first; i < history.Count; i++)
            {
                context += $"\n- {history[i]}";
            }
        }
        return context;
    }

    public string GetItemData(ContextItem item, ItemDataQuery q)
    {
        List<string> dataParts = new(10);

        GetItemData(dataParts, item, q);
        return $"{{{string.Join(", ", dataParts)}}}";
    }

    public List<string> GetItemData(List<string> dataParts, ContextItem item, ItemDataQuery q)
    {
        dataParts.Add($"name: {item.GetName()}");

        if (q.inclPosition)
            dataParts.Add($"position: {item.transform.position}");

        if (q.inclRotation)
            dataParts.Add($"rotation: {item.transform.eulerAngles}");

        // Read interaction capabilities directly from UseInteractable in the scene
        var interactable = item.transform.GetComponent<UseInteractable>();
        var usableTargets = interactable != null
            ? UseInteractionResolver.GetUsableTargets(item.transform)
            : null;

        if (usableTargets != null && usableTargets.Count > 0)
        {
            dataParts.Add("usable: true");
            dataParts.Add($"usableOn: [{string.Join(", ", usableTargets.Select(x => x.name))}]");
        }
        else
        {
            dataParts.Add("usable: false");
        }

        // Objects like the Door can be used directly (empty hands or an incompatible held item)
        if (interactable != null && interactable.StandaloneProfile != null)
            dataParts.Add("usableDirectly: true");

        dataParts.Add($"grabbable: {item.grabbable}");

        // An item lying on another item, like the Syringe on the Tray, is its child object in the scene
        EnvironmentItemTag under = item.transform.parent != null
            ? item.transform.parent.GetComponentInParent<EnvironmentItemTag>()
            : null;
        if (under != null)
            dataParts.Add($"on: {under.name}");

        if (q.inclReachable)
        {
            if (!q.inclBounds) item.RecalculateBounds();

            var blocked = new List<string>();
            foreach (var agent in agents)
            {
                var nav = agent.GetComponent<NavMeshAgent>();
                var r = GetReach(nav, item);
                if (r != Reach.Reachable)
                {
                    blocked.Add($"{agent.name}({r.ToString().ToLower()})");
                    Debug.Log($"{item.GetName()} is not reachable for {agent.name}");
                }
            }
            dataParts.Add(blocked.Count == 0 ? "reachable: true" : $"notReachableBy: [{string.Join(", ", blocked)}]");
        }

        if (q.inclBounds)
        {
            item.RecalculateBounds();
            dataParts.Add($"boundsCenter: {item.boundingBox.center}");
            dataParts.Add($"boundsSize: {item.boundingBox.size}");
        }

        if (q.inclNeighbors)
        {
            if (!q.inclBounds) item.RecalculateBounds();
            try
            {
                item.FindNeighbors();
            }
            catch (System.Exception e)
            {
                Debug.LogError(e);
                Debug.LogError("Error on item: " + item.transform);
            }

            var neighborNames = new List<string>(item.neighbors.Length);
            foreach (var neighbor in item.neighbors)
                neighborNames.Add(neighbor.name);

            dataParts.Add($"neighbors: [{string.Join(", ", neighborNames)}]");
        }

        if (!string.IsNullOrEmpty(item.description))
            dataParts.Add($"description: {item.description}");

        return dataParts;
    }

    string GetSpotsContext(string result)
    {
        result += "These are walk spots: ";
        string[] spotJsons = new string[this.spots.Count];
        for (int i = 0; i < spots.Count; i++)
        {
            var spot = spots[i];
            spotJsons[i] = GetItemData(spot, new ItemDataQuery(
                includePosition: true, 
                includeRotation: false, 
                includeBounds: false, 
                includeNeighbors: false,
                includeDescription: false,
                includeReachable: true
            ));
        }
        return $"{result}[{string.Join(',', spotJsons)}]";
    }

    string GetNpcContext(string context)
    {
        if (agents.Count == 0)
        {
            context += "There are no agents in the scene.";
            return context;
        }
        List<string> npcDataParts = new(10);
        List<string> npcs = new(2);
        foreach (var agent in agents)
        {
            GetItemData(
            npcDataParts,
            new ContextItem { transform = agent.transform },
                new ItemDataQuery(
                    includePosition: true,
                    includeRotation: true,
                    includeBounds: true,
                    includeNeighbors: false,
                    includeDescription: true,
                    includeReachable: true
                )
            );
            Transform rightHandItem = agent.GetItem();
            npcDataParts.Add($"itemInRightHand: {(rightHandItem == null ? "None" : rightHandItem.name)}");
            npcDataParts.Add($"emotionalState: {agent.EmotionalStateHandler.CurrentEmotion?.name ?? "Neutral"}");
            npcs.Add( $"{{{string.Join(", ", npcDataParts)}}}");
            npcDataParts.Clear();
        }
        
        context += $"These are all emotions/posture states that any npc can be in: [{string.Join(", ", agents[0].EmotionalStateHandler.GetEmotionalStateSOsCopy().Select(x => x.name))}]";
        context += $"\nThese are the agents: [{string.Join(", ", npcs)}]\n";
        return context ;
    }

    [ContextMenu("Update Bounds and Neighbours")]
    public void UpdateBoundsAndNeighbours()
    {
        foreach (var item in environment)
        {
            item.RecalculateBounds();
            item.FindNeighbors();
        }
    }
}