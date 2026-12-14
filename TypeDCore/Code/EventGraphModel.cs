using System;
using System.Collections.Generic;
using System.Linq;
using TypeD.Helpers;
using TypeD.Models.Data;
using TypeOEngine.Typedeaf.Core.Engine;
using TypeOEngine.Typedeaf.Core.Engine.Events;

namespace TypeDCore.Code;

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

    public static string SignalKey(EventSignalDefinition signal) => signal.Name + ":" + signal.EventType.FullName;

    public static string PayloadTypeName(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new InvalidOperationException("An event payload type is required to generate its handler.");
        var type = Type.GetType(name) ?? AppDomain.CurrentDomain.GetAssemblies()
            .Select(assembly => assembly.GetType(name)).FirstOrDefault(type => type != null)
            ?? throw new InvalidOperationException($"Event payload type '{name}' must be loaded to generate its handler.");
        return TypeName(type);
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

    public static IReadOnlyList<EventSignalDefinition> Signals(Component root, string key, Project project = null)
    {
        IEnumerable<EventSignalDefinition> signals;
        if (key == EventGraph.GlobalKey)
            signals = AppDomain.CurrentDomain.GetAssemblies().SelectMany(assembly => assembly.GetTypes())
                .Where(type => type.IsVisible && !type.ContainsGenericParameters && typeof(TypeOObject).IsAssignableFrom(type))
                .SelectMany(EventSignal.GetDefinitions).Where(signal => signal.Global);
        else
        {
            var component = FindComponent(root, key);
            signals = component == null ? Enumerable.Empty<EventSignalDefinition>()
                : EventSignal.GetDefinitions(RuntimeType(component, project));
        }
        return signals.DistinctBy(SignalKey).OrderBy(signal => signal.Name, StringComparer.Ordinal)
            .ThenBy(signal => signal.EventType.FullName, StringComparer.Ordinal).ToList();
    }

    public static EventSignalDefinition ResolveSignal(Component root, EventConnection connection, Project project = null)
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

    public static IReadOnlyList<EventInputDefinition> Inputs(Component root, string key, Project project = null)
    {
        var component = FindComponent(root, key);
        if (component == null) return Array.Empty<EventInputDefinition>();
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
        return inputs.OrderBy(input => input.Name, StringComparer.Ordinal).ToList();
    }

    public static EventInputDefinition ResolveInput(Component root, EventConnection connection, Type eventType, Project project = null)
    {
        var input = Inputs(root, connection.Target, project).SingleOrDefault(input => input.Name == connection.Input)
            ?? throw new InvalidOperationException($"Event input '{connection.Input}' is not exposed by '{connection.Target}'.");
        if (!input.Accepts(eventType))
            throw new InvalidOperationException($"Event input '{connection.Input}' on '{connection.Target}' does not accept '{eventType.FullName}'.");
        return input;
    }

    public static void Validate(Component root, Project project = null)
    {
        if (root.EventGraph.Connections.Count == 0) return;
        var handlers = new HashSet<string>(StringComparer.Ordinal);
        foreach (var connection in root.EventGraph.Connections)
        {
            if (connection.Input == null && (string.IsNullOrWhiteSpace(connection.Handler) ||
                CSharpIdentifier.Sanitize(connection.Handler) != connection.Handler || !handlers.Add(connection.Handler)))
                throw new InvalidOperationException($"Event handler '{connection.Handler}' must be a unique C# identifier.");
            if (connection.Input != null && connection.Handler != null)
                throw new InvalidOperationException("An event connection must target either a named input or a generated handler, not both.");
            if (FindComponent(root, connection.Target) == null)
                throw new InvalidOperationException($"Event target '{connection.Target}' no longer exists.");
            if (connection.Source != EventGraph.GlobalKey && FindComponent(root, connection.Source) == null)
                throw new InvalidOperationException($"Event source '{connection.Source}' no longer exists.");
            var signal = ResolveSignal(root, connection, project);
            if (connection.Input != null) ResolveInput(root, connection, signal.EventType, project);
            connection.Signal ??= signal.Name;
        }
    }
}
