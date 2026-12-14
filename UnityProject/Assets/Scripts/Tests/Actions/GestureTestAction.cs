using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using UnityEngine;

public class GestureTestAction : IAgentAction
{
    public string Name => "gestureTest";

    struct QueuedGesture
    {
        public string name;
        public IReadOnlyDictionary<string, string> args;
    }

    static readonly IReadOnlyDictionary<string, string> EmptyArgs = new Dictionary<string, string>();
    static Dictionary<string, IGestureHandler> cachedHandlers;

    static Dictionary<string, IGestureHandler> GetHandlers()
    {
        if (cachedHandlers != null) return cachedHandlers;

        cachedHandlers = new Dictionary<string, IGestureHandler>();
        Type gestureBaseType = typeof(IGestureHandler);

        var gestureTypes = UnityEngine.Assemblies.CurrentAssemblies.GetLoadedAssemblies()
            .SelectMany(SafeGetTypes)
            .Where(t => gestureBaseType.IsAssignableFrom(t)
                     && !t.IsInterface
                     && !t.IsAbstract
                     && t.GetConstructor(Type.EmptyTypes) != null);

        foreach (var type in gestureTypes)
        {
            try
            {
                var instance = (IGestureHandler)Activator.CreateInstance(type);
                cachedHandlers[instance.Name] = instance;
            }
            catch (Exception e)
            {
                Debug.LogError($"[GestureTestAction] Failed to instantiate {type.Name}: {e.Message}");
            }
        }

        Debug.Log($"[GestureTestAction] Registered {cachedHandlers.Count} gestures: {string.Join(", ", cachedHandlers.Keys)}");
        return cachedHandlers;
    }

    static IEnumerable<Type> SafeGetTypes(Assembly assembly)
    {
        try
        {
            return assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException e)
        {
            return e.Types.Where(t => t != null);
        }
    }

    public string TryBuild(ActionData action, AgentSystem context, NPC agent, out AnimAction result)
    {
        result = default;

        if (action.parameters == null || action.parameters.Length == 0)
            return "gestureTest requires at least 1 parameter (gesture tags or names)";

        var handlers = GetHandlers();
        var queue = new Queue<QueuedGesture>();
        float delayBetween = 0f;

        foreach (string rawParam in action.parameters)
        {
            if (string.IsNullOrWhiteSpace(rawParam)) continue;

            string trimmed = rawParam.Trim();

            // Optional delay parameter, e.g. "delay=0.5"
            if (trimmed.StartsWith("delay=", StringComparison.OrdinalIgnoreCase) &&
                float.TryParse(trimmed.Substring(6), NumberStyles.Float, CultureInfo.InvariantCulture, out float parsedDelay))
            {
                delayBetween = Mathf.Max(0f, parsedDelay);
                continue;
            }

            // Support bare gesture names like "nod" as well as tag strings like "[nod]" or "[simpleHeadGesture name=\"...\"]"
            if (!trimmed.Contains("[") && handlers.ContainsKey(trimmed))
            {
                queue.Enqueue(new QueuedGesture { name = trimmed, args = EmptyArgs });
                continue;
            }

            ParsedLine parsed = LineParser.Parse(rawParam);
            foreach (var marker in parsed.Markers)
            {
                queue.Enqueue(new QueuedGesture { name = marker.Name, args = marker.Args });
            }
        }

        if (queue.Count == 0)
            return "gestureTest found no gesture markers in parameters";

        IEnumerator Behavior()
        {
            int total = queue.Count;
            int index = 0;

            while (queue.Count > 0)
            {
                if (agent == null) yield break;

                index++;
                QueuedGesture current = queue.Dequeue();

                if (!handlers.TryGetValue(current.name, out var handler))
                {
                    Debug.LogWarning($"[GestureTestAction] ({index}/{total}) Unknown gesture '{current.name}', skipping.");
                    continue;
                }

                string argsInfo = current.args != null && current.args.Count > 0
                    ? string.Join(", ", current.args.Select(kv => $"{kv.Key}={kv.Value}"))
                    : "none";

                Debug.Log($"[GestureTestAction] ({index}/{total}) Playing '{current.name}' (layer: {handler.Layer}, args: {argsInfo})");

                yield return handler.Execute(context, action, current.args, agent);

                Debug.Log($"[GestureTestAction] ({index}/{total}) Finished '{current.name}'");

                if (delayBetween > 0f && queue.Count > 0)
                    yield return new WaitForSeconds(delayBetween);
            }

            Debug.Log("[GestureTestAction] All queued gestures finished.");
        }

        result = new AnimAction(action, null, Behavior(), null);
        return null;
    }
}