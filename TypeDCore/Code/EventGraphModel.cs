using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using TypeD.Helpers;
using TypeD.Models.Data;
using TypeOEngine.Typedeaf.Core.Engine;
using TypeOEngine.Typedeaf.Core.Engine.Events;
using TypeOEngine.Typedeaf.Core.Entities.Drawables;
using TypeOEngine.Typedeaf.Core.Entities.Interfaces;

namespace TypeDCore.Code;

internal sealed record EventGraphSignal(string Name, Type EventType, bool Global);
internal sealed record EventGraphInput(string Name, Type EventType, EventInputDefinition Definition = null,
    string Label = null, string StateId = null, string StateAction = null);

/// <summary>Resolves graph nodes and checks connections before generating code.</summary>
internal static class EventGraphModel
{
    public static void ValidateNodeKeys(Component root)
    {
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (key, component) in Components(root))
        {
            if (!ReferenceEquals(component, root) && (string.IsNullOrWhiteSpace(component.ID) || component.ID.Contains('/')))
                throw new InvalidOperationException($"Child '{component.Name}' ({component.FullName}) needs a nonempty identifier without '/'.");
            if (key == EventGraph.GlobalKey || !keys.Add(key))
                throw new InvalidOperationException($"Component node identifier '{key}' is not unique. Restore unique child identifiers before editing the graph.");
        }
        foreach (var node in root.EventGraph.Nodes.Where(node => node.Repeater.HasValue)
                     .Concat(root.EventGraph.Nodes.Where(node => node.CustomConditionName != null)))
            if (string.IsNullOrWhiteSpace(node.Key) || node.Key == EventGraph.GlobalKey || !keys.Add(node.Key))
                throw new InvalidOperationException("Graph-owned nodes must have unique keys that do not conflict with component nodes.");
    }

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

    public static EventGraphNode FindCondition(Component root, string key)
        => root.EventGraph.Nodes.FirstOrDefault(node => node.Key == key && node.CustomConditionName != null);

    public static string ConditionMethodName(Component root, EventGraphNode node) => EventGraphMethodNames.Conditions(root)[node];

    public static string SignalKey(EventGraphSignal signal) => signal.Name + ":" + signal.EventType.FullName;

    public static string HandlerMethodName(string name) => "Handle_" + name;

    public static IReadOnlyList<Type> EventTypes() => AppDomain.CurrentDomain.GetAssemblies()
        .SelectMany(assembly => assembly.GetTypes())
        .Where(type => type.IsVisible && !type.ContainsGenericParameters && typeof(TypeOEvent).IsAssignableFrom(type))
        .DistinctBy(type => type.FullName).OrderBy(type => type.FullName, StringComparer.Ordinal).ToList();

    private static IEnumerable<Component> Declarations(Component component)
    {
        for (var current = component; current != null; current = current.BaseInheritedComponent)
            yield return current;
    }

    internal static IEnumerable<string> TimelineSignals(Component component)
    {
        if (component?.HasInterface(typeof(IAnimationPlayer)) != true ||
            component.Properties.FirstOrDefault(property => property.Name == nameof(IAnimationPlayer.Clip))?.Value is not AnimationClip clip)
            return Enumerable.Empty<string>();
        return clip.Layers.SelectMany(layer => layer.Events).Select(marker => marker.Name).Distinct(StringComparer.Ordinal);
    }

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
        else if (FindCondition(root, key) != null)
            signals = new[] { new EventGraphSignal("BecameTrue", typeof(TypeOEvent), false) };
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
                    .Select(signal => new EventGraphSignal(signal.Name, signal.EventType, signal.Global))
                    .Where(signal => !Declarations(component).SelectMany(declaring => declaring.EventGraph.Emitters)
                        .Any(emitter => emitter.Name == signal.Name))
                    .Concat(Declarations(component).SelectMany(declaring => declaring.EventGraph.Emitters)
                        .Select(emitter => new EventGraphSignal(emitter.Name, ResolvePayloadType(emitter.EventType), false)))
                    .Concat(TimelineSignals(component).Select(name => new EventGraphSignal(name, typeof(TypeOEvent), false)));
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
        if (FindCondition(root, key) != null)
            return new[] { new EventGraphInput("Trigger", typeof(TypeOEvent)) };
        if (FindRepeater(root, key) is { } repeater)
        {
            var names = repeater.Repeater == EventRepeaterKind.PassThrough ? new[] { "In" } : new[] { "A", "B" };
            return names.Select(name => new EventGraphInput(name, typeof(TypeOEvent))).ToList();
        }
        var component = FindComponent(root, key);
        if (component == null) return Array.Empty<EventGraphInput>();
        if (component.IsBasedOn(typeof(TypeOEngine.Typedeaf.Core.LogicStateDefinition)))
            return StateInputs(component, false);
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
        var result = inputs.OrderBy(input => input.Name, StringComparer.Ordinal)
            .Select(input => new EventGraphInput(input.Name, input.EventType, input)).ToList();
        var authored = Declarations(component).SelectMany(declaring => declaring.EventGraph.Inputs).ToList();
        result.RemoveAll(input => authored.Any(port => port.Name == input.Name));
        result.AddRange(authored.Select(port => new EventGraphInput(port.Name, ResolvePayloadType(port.EventType))));
        return result.OrderBy(input => input.Name, StringComparer.Ordinal).ToList();
    }

    private static IReadOnlyList<EventGraphInput> StateInputs(Component state, bool includeName) =>
        new[] { "Activate", "Deactivate", "Toggle" }.Select(action =>
            new EventGraphInput("$state:" + action + ":" + state.ID, null, null,
                includeName ? action + " " + state.Name : action, state.ID, action)).ToList();

    public static EventGraphInput ConnectionInput(Component root, EventConnection connection, Project project = null)
    {
        var input = Inputs(root, connection.Target, project).SingleOrDefault(input => input.Name == connection.Input);
        if (input != null) return input;
        // Keep already-authored state connections valid without offering automatic state ports on Logic nodes.
        var component = FindComponent(root, connection.Target);
        if (component?.IsBasedOn(typeof(TypeOEngine.Typedeaf.Core.Logic)) == true)
            return Declarations(component).SelectMany(declaring => declaring.Children)
                .Where(state => !state.Removed && state.IsBasedOn(typeof(TypeOEngine.Typedeaf.Core.LogicStateDefinition)) &&
                    (connection.Target == EventGraph.SelfKey || state.Public))
                .SelectMany(state => StateInputs(state, true)).FirstOrDefault(input => input.Name == connection.Input)
                ?? throw new InvalidOperationException($"Event input '{connection.Input}' is not exposed by '{connection.Target}'.");
        throw new InvalidOperationException($"Event input '{connection.Input}' is not exposed by '{connection.Target}'.");
    }

    public static void ResolveInput(Component root, EventConnection connection, Type eventType, Project project = null)
    {
        var input = ConnectionInput(root, connection, project);
        if (input.EventType != null && !input.EventType.IsAssignableFrom(eventType) && !EventGraphPayload.CanConfigure(input.EventType))
            throw new InvalidOperationException($"Event input '{connection.Input}' on '{connection.Target}' does not accept '{eventType.FullName}'.");
        if (connection.PayloadValues?.Count > 0)
            EventGraphPayload.Validate(input.EventType, connection.PayloadValues,
                TypeD.ViewModel.ViewModelBase.ResourceModel?.Get<TypeD.Models.Interfaces.IPropertyModel>());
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
        ValidatePorts(root, project);
        var repeaters = root.EventGraph.Nodes.Where(node => node.Repeater.HasValue).ToList();
        var conditions = root.EventGraph.Nodes.Where(node => node.CustomConditionName != null).ToList();
        var ownedNodes = repeaters.Concat(conditions).ToList();
        if (ownedNodes.Any(node => string.IsNullOrWhiteSpace(node.Key) || node.Key == EventGraph.GlobalKey) ||
            ownedNodes.Select(node => node.Key).Distinct(StringComparer.Ordinal).Count() != ownedNodes.Count ||
            ownedNodes.Any(node => FindComponent(root, node.Key) != null))
            throw new InvalidOperationException("Graph-owned nodes must have unique keys that do not conflict with component nodes.");
        if (conditions.Any(node => string.IsNullOrWhiteSpace(node.CustomConditionName)))
            throw new InvalidOperationException("Condition repeaters must have names.");
        if (repeaters.Any(node => !Enum.IsDefined(node.Repeater.Value)))
            throw new InvalidOperationException("Event repeater nodes must have a valid kind.");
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
            var targetCondition = FindCondition(root, connection.Target);
            if ((targetRepeater != null || targetCondition != null) && connection.Input == null)
                throw new InvalidOperationException($"Graph node '{connection.Target}' must be connected to a named input.");
            if (connection.Input == null && (string.IsNullOrWhiteSpace(connection.Handler) ||
                CSharpIdentifier.Sanitize(connection.Handler) != connection.Handler || !handlers.Add(connection.Handler)))
                throw new InvalidOperationException($"Event handler '{connection.Handler}' must be a unique C# identifier.");
            if (connection.Input != null && connection.Handler != null)
                throw new InvalidOperationException("An event connection must target either a named input or a generated handler, not both.");
            if (connection.Input == null && connection.PayloadValues?.Count > 0)
                throw new InvalidOperationException("Payload properties can only be configured on named event inputs.");
            if (targetRepeater == null && targetCondition == null && FindComponent(root, connection.Target) == null)
                throw new InvalidOperationException($"Event target '{connection.Target}' no longer exists.");
            if (connection.Source != EventGraph.GlobalKey && FindRepeater(root, connection.Source) == null &&
                FindCondition(root, connection.Source) == null && FindComponent(root, connection.Source) == null)
                throw new InvalidOperationException($"Event source '{connection.Source}' no longer exists.");
            var signal = ResolveSignal(root, connection, project);
            if (connection.Input != null) ResolveInput(root, connection, signal.EventType, project);
            connection.Signal ??= signal.Name;
        }
    }

    public static void ValidatePorts(Component component, Project project = null)
    {
        var ports = component.EventGraph.Inputs.Concat(component.EventGraph.Emitters).ToList();
        if (ports.Any(port => string.IsNullOrWhiteSpace(port.Name) || CSharpIdentifier.Sanitize(port.Name) != port.Name) ||
            ports.Select(port => port.Name).Distinct(StringComparer.Ordinal).Count() != ports.Count)
            throw new InvalidOperationException("Event handlers and emitters must have unique C# member names.");
        var implementations = component.EventGraph.Inputs.Select(input => HandlerMethodName(input.Name)).ToHashSet(StringComparer.Ordinal);
        if (ports.Any(port => implementations.Contains(port.Name)))
            throw new InvalidOperationException("Event member names cannot conflict with generated handler implementation names.");
        foreach (var input in component.EventGraph.Inputs)
            if (component.EventGraph.Handlers.Any(handler => handler.Name == HandlerMethodName(input.Name) &&
                (handler.EventType != input.EventType || handler.TargetType != null)))
                throw new InvalidOperationException($"Handler implementation '{HandlerMethodName(input.Name)}' already exists with a different signature.");
        var inheritedNames = Declarations(component.BaseInheritedComponent)
            .SelectMany(declaring => declaring.EventGraph.Inputs.Concat(declaring.EventGraph.Emitters))
            .Select(port => port.Name).ToHashSet(StringComparer.Ordinal);
        var runtimeType = ports.Count == 0 ? null : RuntimeType(component, project);
        foreach (var port in ports)
        {
            ResolvePayloadType(port.EventType);
            if (port.Name == component.ClassName || inheritedNames.Contains(port.Name) ||
                Declarations(component).Any(declaring => declaring.CustomProperties.Any(property => property.Name == port.Name)) ||
                component.Children.Any(child => !child.Removed && CSharpIdentifier.Sanitize(child.Name) == port.Name) ||
                component.EventGraph.Handlers.Any(handler => handler.Name == port.Name))
                throw new InvalidOperationException($"Event member '{port.Name}' conflicts with an existing component member.");
            var conflicting = runtimeType.GetMember(port.Name, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static).Any(member =>
                member.DeclaringType.FullName != component.FullName ||
                (component.EventGraph.Inputs.Contains(port)
                    ? member is not MethodInfo method ||
                        method.GetCustomAttributes(typeof(TypeOEngine.Typedeaf.Core.Attributes.TypeOEventHandlerAttribute), true).Length == 0 ||
                        method.GetParameters().Length != 1 || method.GetParameters()[0].ParameterType.FullName != port.EventType
                    : member is not PropertyInfo property ||
                        property.PropertyType != typeof(EventSignal<>).MakeGenericType(ResolvePayloadType(port.EventType))));
            if (conflicting)
                throw new InvalidOperationException($"Event member '{port.Name}' conflicts with an existing runtime member.");
        }
        var code = component.Template?.Code;
        if (ports.Count == 0 || code?.Project == null || !System.IO.File.Exists(code.FilePath())) return;
        var syntax = CSharpSyntaxTree.ParseText(System.IO.File.ReadAllText(code.FilePath()));
        var declaration = syntax.GetRoot().DescendantNodes().OfType<ClassDeclarationSyntax>()
            .FirstOrDefault(node => node.Identifier.ValueText == component.ClassName &&
                string.Join(".", node.Ancestors().OfType<BaseNamespaceDeclarationSyntax>()
                    .Reverse().Select(item => item.Name.ToString())) == component.Namespace);
        if (declaration == null) return;
        foreach (var port in ports)
            if (declaration.Members.Any(member => member switch
            {
                MethodDeclarationSyntax method => method.Identifier.ValueText == port.Name,
                PropertyDeclarationSyntax property => property.Identifier.ValueText == port.Name,
                FieldDeclarationSyntax field => field.Declaration.Variables.Any(variable => variable.Identifier.ValueText == port.Name),
                _ => false
            }))
                throw new InvalidOperationException($"Event member '{port.Name}' conflicts with a member in the component's user source.");
    }
}
