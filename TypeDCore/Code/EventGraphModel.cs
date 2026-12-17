using System;
using System.Collections.Generic;
using System.Linq;
using TypeD.Helpers;
using TypeD.Models.Data;
using TypeOEngine.Typedeaf.Core.Engine;
using TypeOEngine.Typedeaf.Core.Engine.Events;

namespace TypeDCore.Code;

internal sealed record EventGraphSignal(string Name, Type EventType, bool Global);
internal sealed record EventGraphInput(string Name, Type EventType, EventInputDefinition Definition = null);

/// <summary>Resolves graph nodes and checks connections before generating code.</summary>
internal static class EventGraphModel
{
    public static IEnumerable<(string Key, Component Component)> Components(Component root, string prefix = "")
    {
        yield return (prefix, root);
        foreach (var child in root.Children.Where(child => !child.Removed))
        {
            var key = prefix.Length == 0 ? child.ID : prefix + "/" + child.ID;
            foreach (var node in Components(child, key))
                yield return node;
        }
    }

    public static Component FindComponent(Component root, string key)
        => Components(root).FirstOrDefault(node => node.Key == key).Component;

    public static EventGraphNode FindRepeater(Component root, string key)
        => root.EventGraph.Nodes.FirstOrDefault(node => node.Key == key && node.Repeater.HasValue);

    public static string SignalKey(EventGraphSignal signal) => signal.Name + ":" + signal.EventType.FullName;

    public static string PayloadTypeName(string name)
        => TypeName(ResolvePayloadType(name));

    private static Type ResolvePayloadType(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new InvalidOperationException("An event payload type is required to generate its handler.");
        var type = Type.GetType(name) ?? AppDomain.CurrentDomain.GetAssemblies()
            .Select(assembly => assembly.GetType(name)).FirstOrDefault(type => type != null)
            ?? throw new InvalidOperationException($"Event payload type '{name}' must be loaded to generate its handler.");
        if (!typeof(TypeOEvent).IsAssignableFrom(type))
            throw new InvalidOperationException($"Event payload type '{name}' must derive from TypeOEvent.");
        return type;
    }

    private static string TypeName(Type type)
    {
        if (type.IsArray)
            return TypeName(type.GetElementType()) + "[" + new string(',', type.GetArrayRank() - 1) + "]";
        var arguments = type.GetGenericArguments();
        var argumentIndex = 0;
        var parts = (type.IsGenericType ? type.GetGenericTypeDefinition() : type).FullName.Split('+');
        for (var index = 0; index < parts.Length; index++)
        {
            var tick = parts[index].IndexOf('`');
            if (tick < 0) continue;
            var count = int.Parse(parts[index].Substring(tick + 1), System.Globalization.CultureInfo.InvariantCulture);
            parts[index] = parts[index].Substring(0, tick) + "<" +
                string.Join(", ", arguments.Skip(argumentIndex).Take(count).Select(TypeName)) + ">";
            argumentIndex += count;
        }
        return "global::" + string.Join(".", parts);
    }

    private static Type RuntimeType(Component component, Project project)
    {
        for (var current = component; current != null; current = current.BaseInheritedComponent)
        {
            var type = project?.Assembly?.GetType(current.FullName) ??
                AppDomain.CurrentDomain.GetAssemblies().Select(assembly => assembly.GetType(current.FullName)).FirstOrDefault(type => type != null);
            if (type != null)
            {
                if (!typeof(TypeOObject).IsAssignableFrom(type))
                    throw new InvalidOperationException($"Event component '{current.FullName}' must derive from TypeOObject.");
                return type;
            }
        }
        throw new InvalidOperationException($"Build the game to discover event properties for '{component.FullName}'.");
    }

    public static IReadOnlyList<EventGraphSignal> Signals(Component root, string key, Project project = null)
    {
        IEnumerable<EventGraphSignal> signals;
        if (key == EventGraph.GlobalKey)
            signals = AppDomain.CurrentDomain.GetAssemblies().SelectMany(assembly => assembly.GetTypes())
                .Where(type => type.IsVisible && !type.ContainsGenericParameters && typeof(TypeOObject).IsAssignableFrom(type))
                .SelectMany(EventSignal.GetDefinitions).Where(signal => signal.Global)
                .Select(signal => new EventGraphSignal(signal.Name, signal.EventType, signal.Global));
        else if (FindRepeater(root, key) is { } repeater)
        {
            var eventType = RepeaterEventType(root, repeater.Key);
            signals = eventType == null
                ? Enumerable.Empty<EventGraphSignal>()
                : new[] { new EventGraphSignal("Output", eventType, false) };
        }
        else
        {
            var component = FindComponent(root, key);
            signals = component == null ? Enumerable.Empty<EventGraphSignal>()
                : EventSignal.GetDefinitions(RuntimeType(component, project))
                    .Select(signal => new EventGraphSignal(signal.Name, signal.EventType, signal.Global));
        }
        return signals.DistinctBy(SignalKey).OrderBy(signal => signal.Name, StringComparer.Ordinal)
            .ThenBy(signal => signal.EventType.FullName, StringComparer.Ordinal).ToList();
    }

    public static EventGraphSignal ResolveSignal(Component root, EventConnection connection, Project project = null)
    {
        var matches = Signals(root, connection.Source, project)
            .Where(signal => signal.EventType.FullName == connection.EventType &&
                (connection.Signal == null || signal.Name == connection.Signal)).ToList();
        if (matches.Count != 1)
            throw new InvalidOperationException(connection.Signal == null
                ? $"Legacy event connection '{connection.Handler}' matches {matches.Count} exposed signals. Disconnect and rewire it."
                : $"Event signal '{connection.Signal}' ({connection.EventType}) is not uniquely exposed by '{connection.Source}'.");
        return matches[0];
    }

    public static IReadOnlyList<EventGraphInput> Inputs(Component root, string key, Project project = null)
    {
        if (FindRepeater(root, key) is { } repeater)
        {
            var names = repeater.Repeater == EventRepeaterKind.PassThrough ? new[] { "In" } : new[] { "A", "B" };
            return names.Select(name => new EventGraphInput(name, typeof(TypeOEvent))).ToList();
        }
        var component = FindComponent(root, key);
        if (component == null) return Array.Empty<EventGraphInput>();
        var runtimeType = RuntimeType(component, project);
        var inputs = EventInput.GetDefinitions(runtimeType).ToList();
        for (var current = component; current != null; current = current.BaseInheritedComponent)
            foreach (var contract in current.Interfaces.Where(contract => !contract.IsAssignableFrom(runtimeType)))
                foreach (var input in EventInput.GetDefinitions(contract))
                {
                    if (input.Method.DeclaringType.IsAssignableFrom(runtimeType) ||
                        inputs.Any(existing => !existing.Method.DeclaringType.IsInterface &&
                            existing.Method.Name == input.Method.Name &&
                            existing.Method.GetParameters().Select(parameter => parameter.ParameterType)
                                .SequenceEqual(input.Method.GetParameters().Select(parameter => parameter.ParameterType)))) continue;
                    var existing = inputs.SingleOrDefault(existing => existing.Name == input.Name);
                    if (existing != null && existing.Method != input.Method)
                        throw new InvalidOperationException($"Event input '{component.FullName}.{input.Name}' has conflicting declarations.");
                    if (existing == null) inputs.Add(input);
                }
        return inputs.OrderBy(input => input.Name, StringComparer.Ordinal)
            .Select(input => new EventGraphInput(input.Name, input.EventType, input)).ToList();
    }

    public static void ResolveInput(Component root, EventConnection connection, Type eventType, Project project = null)
    {
        var input = Inputs(root, connection.Target, project).SingleOrDefault(input => input.Name == connection.Input)
            ?? throw new InvalidOperationException($"Event input '{connection.Input}' is not exposed by '{connection.Target}'.");
        if (input.EventType != null && !input.EventType.IsAssignableFrom(eventType))
            throw new InvalidOperationException($"Event input '{connection.Input}' on '{connection.Target}' does not accept '{eventType.FullName}'.");
    }

    public static Type RepeaterEventType(Component root, string key)
        => RepeaterEventType(root.EventGraph, FindRepeater(root, key));

    public static Type RepeaterEventType(EventGraph graph, EventGraphNode repeater)
    {
        var selection = repeater.RepeaterOutput;
        if (selection == "TypeOEvent" || (selection != null && repeater.Repeater == EventRepeaterKind.Or))
            return typeof(TypeOEvent);
        var names = graph.Connections
            .Where(connection => connection.Target == repeater.Key &&
                (selection == null || connection.Input == selection))
            .Select(connection => connection.EventType)
            .Where(name => !string.IsNullOrWhiteSpace(name))
            .Distinct(StringComparer.Ordinal).ToList();
        if (names.Count == 0 && selection == null)
            names = graph.Connections.Where(connection => connection.Source == repeater.Key)
                .Select(connection => connection.EventType).Where(name => !string.IsNullOrWhiteSpace(name))
                .Distinct(StringComparer.Ordinal).ToList();
        if (names.Count > 1)
            return typeof(TypeOEvent);
        return names.Count == 0 ? (selection == null ? null : typeof(TypeOEvent)) : ResolvePayloadType(names[0]);
    }

    public static void Validate(Component root, Project project = null)
    {
        var repeaters = root.EventGraph.Nodes.Where(node => node.Repeater.HasValue).ToList();
        if (repeaters.Any(node => string.IsNullOrWhiteSpace(node.Key) || node.Key == EventGraph.GlobalKey) ||
            repeaters.Select(node => node.Key).Distinct(StringComparer.Ordinal).Count() != repeaters.Count ||
            repeaters.Any(node => FindComponent(root, node.Key) != null || !Enum.IsDefined(node.Repeater.Value)))
            throw new InvalidOperationException("Event repeater nodes must have unique keys that do not conflict with component nodes.");
        foreach (var repeater in repeaters)
            if (repeater.RepeaterOutput != null && repeater.RepeaterOutput != "TypeOEvent" &&
                (repeater.Repeater == EventRepeaterKind.PassThrough
                    ? repeater.RepeaterOutput != "In" : repeater.RepeaterOutput is not ("A" or "B")))
                throw new InvalidOperationException($"Output '{repeater.RepeaterOutput}' is not valid for repeater '{repeater.Key}'.");
        if (root.EventGraph.Connections.Count == 0) return;

        var handlers = new HashSet<string>(StringComparer.Ordinal);
        foreach (var connection in root.EventGraph.Connections)
        {
            var targetRepeater = FindRepeater(root, connection.Target);
            if (targetRepeater != null && connection.Input == null)
                throw new InvalidOperationException($"Event repeater '{connection.Target}' must be connected to a named input.");
            if (connection.Input == null && (string.IsNullOrWhiteSpace(connection.Handler) ||
                CSharpIdentifier.Sanitize(connection.Handler) != connection.Handler || !handlers.Add(connection.Handler)))
                throw new InvalidOperationException($"Event handler '{connection.Handler}' must be a unique C# identifier.");
            if (connection.Input != null && connection.Handler != null)
                throw new InvalidOperationException("An event connection must target either a named input or a generated handler, not both.");
            if (targetRepeater == null && FindComponent(root, connection.Target) == null)
                throw new InvalidOperationException($"Event target '{connection.Target}' no longer exists.");
            if (connection.Source != EventGraph.GlobalKey && FindRepeater(root, connection.Source) == null &&
                FindComponent(root, connection.Source) == null)
                throw new InvalidOperationException($"Event source '{connection.Source}' no longer exists.");
            var signal = ResolveSignal(root, connection, project);
            if (connection.Input != null) ResolveInput(root, connection, signal.EventType, project);
            connection.Signal ??= signal.Name;
        }
    }
}
