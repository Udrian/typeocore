using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using TypeD.Code;
using TypeD.Models.Data;
using TypeDCore.Components;

namespace TypeDCore.Code;

/// <summary>Generates owned event subscriptions and partial handlers after component children are created.</summary>
public abstract class EventComponentCode : ComponentTypeCode
{
    /// <summary>Creates code generation for an event-enabled component.</summary>
    protected EventComponentCode(Component component) : base(component)
    {
        TypeDFile.DynamicFunctions = () => Handlers()
            .Select(handler => new Function($"partial void {handler.Name}({Parameters(handler)})")).ToList();
        var inheritedProperties = TypeDFile.DynamicProperties;
        TypeDFile.DynamicProperties = () =>
        {
            var properties = inheritedProperties?.Invoke() ?? new List<Codalyzer.Property>();
            var services = ServiceTypes();
            for (var i = 0; i < services.Count; i++)
                properties.Add(new Codalyzer.Property($"private global::{services[i]} __typeDGraphService{i}")
                {
                    Attributes = new List<string> { "[global::TypeOEngine.Typedeaf.Core.Attributes.TypeOInject]" }
                });
            return properties;
        };
    }

    private List<string> ServiceTypes() => Component.EventGraph.Connections
        .SelectMany(connection => new[] { connection.Source, connection.Target })
        .Select(key => EventGraphModel.FindComponent(Component, key))
        .Where(component => component?.Template is IGameServiceTemplate)
        .Select(component => component.RootBaseComponent.FullName)
        .Distinct(StringComparer.Ordinal).OrderBy(name => name, StringComparer.Ordinal).ToList();

    private IEnumerable<EventGraphHandler> Handlers()
    {
        var active = Component.EventGraph.Connections.Where(connection => connection.Input == null).Select(connection => new EventGraphHandler
        {
            Name = connection.Handler, EventType = connection.EventType,
            TargetType = connection.Target == EventGraph.SelfKey ? null
                : (EventGraphModel.FindComponent(Component, connection.Target)
                    ?? throw new InvalidOperationException($"Event target '{connection.Target}' no longer exists.")).FullName
        });
        return active.Concat(Component.EventGraph.Handlers).DistinctBy(handler => handler.Name);
    }

    private static string Parameters(EventGraphHandler handler)
        => (handler.TargetType == null ? "" : $"global::{handler.TargetType} target, ") +
            $"{EventGraphModel.PayloadTypeName(handler.EventType)} e";

    /// <inheritdoc/>
    public override void Save()
    {
        base.Save();
        var handlers = Handlers().ToList();
        if (handlers.Count == 0) return;
        var path = FilePath();
        var text = File.ReadAllText(path);
        var syntax = CSharpSyntaxTree.ParseText(text);
        if (syntax.GetDiagnostics().Any(diagnostic => diagnostic.Severity == Microsoft.CodeAnalysis.DiagnosticSeverity.Error))
            throw new InvalidOperationException($"Cannot add event handlers to '{path}' until its C# syntax errors are fixed.");
        var declaration = syntax.GetRoot().DescendantNodes().OfType<ClassDeclarationSyntax>()
            .FirstOrDefault(node => node.Identifier.ValueText == Component.ClassName &&
                string.Join(".", node.Ancestors().OfType<BaseNamespaceDeclarationSyntax>().Reverse().Select(item => item.Name.ToString())) == Component.Namespace)
            ?? throw new InvalidOperationException($"Cannot find class '{Component.FullName}' in '{path}'.");
        var missing = handlers.Where(handler => !declaration.Members.OfType<MethodDeclarationSyntax>()
            .Any(method => method.Identifier.ValueText == handler.Name && (method.Body != null || method.ExpressionBody != null))).ToList();
        if (missing.Count == 0) return;
        var stubs = string.Concat(missing.Select(handler =>
            $"{Environment.NewLine}        partial void {handler.Name}({Parameters(handler)}){Environment.NewLine}        {{{Environment.NewLine}        }}{Environment.NewLine}"));
        File.WriteAllText(path, text.Insert(declaration.CloseBraceToken.SpanStart, stubs + "    "));
    }

    /// <inheritdoc/>
    protected override void TypeDInitializeCode()
    {
        base.TypeDInitializeCode();
        EventGraphModel.Validate(Component, Project);
        var references = new Dictionary<string, string> { [EventGraph.SelfKey] = "this" };
        var serviceTypes = ServiceTypes();
        string Reference(string key)
        {
            if (references.TryGetValue(key, out var existing)) return existing;
            var component = EventGraphModel.FindComponent(Component, key);
            if (component.Template is IGameServiceTemplate)
            {
                var service = $"__typeDGraphService{serviceTypes.IndexOf(component.RootBaseComponent.FullName)}";
                references.Add(key, service);
                return service;
            }
            var separator = key.LastIndexOf('/');
            var parentKey = separator < 0 ? "" : key.Substring(0, separator);
            var parent = EventGraphModel.FindComponent(Component, parentKey);
            var parentReference = Reference(parentKey);
            var type = "global::" + component.FullName;
            var id = Literal(component.ID);
            var path = $"(({parentReference} as global::TypeOEngine.Typedeaf.Core.Engine.Interfaces.IHasParent)?.FullParentPath ?? \"\") + {parentReference}.ID + \"/\" + {id}";
            var lookup = component.RootBaseComponent.FullName switch
            {
                "TypeOEngine.Typedeaf.Core.Engine.DrawStack" => $"{parentReference}.GetDrawStack({id})",
                "TypeOEngine.Typedeaf.Core.Entities.EntityData" => $"{parentReference}.GetDataByID<{type}>({id})",
                "TypeOEngine.Typedeaf.Core.Logic" => $"{parentReference}.Logics.GetLogicByID<{type}>({path})",
                "TypeOEngine.Typedeaf.Core.Entities.Entity" =>
                    (parent.RootBaseComponent.FullName == "TypeOEngine.Typedeaf.Core.Engine.DrawStack"
                        ? Reference(parentKey.Contains('/') ? parentKey.Substring(0, parentKey.LastIndexOf('/')) : "")
                        : parentReference) + $".Entities.GetEntityByID<{type}>({path})",
                "TypeOEngine.Typedeaf.Core.Entities.Drawables.Drawable" =>
                    (parent.RootBaseComponent.FullName == "TypeOEngine.Typedeaf.Core.Engine.DrawStack"
                        ? $"{parentReference}.DrawableManager" : $"{parentReference}.Drawables") +
                    $".GetDrawableByID<{type}>({path})",
                _ => throw new InvalidOperationException($"Event component '{component.FullName}' has no supported object accessor.")
            };
            var variable = $"eventNode{references.Count}";
            Writer.AddLine($"var {variable} = {lookup} ?? throw new System.InvalidOperationException({Literal($"Event node '{key}' not found.")});");
            references.Add(key, variable);
            return variable;
        }

        if(Component.EventGraph.Connections.Count > 0)
        {
                Writer.AddLine("//Events");
        }

        var repeaters = new Dictionary<string, string>();
        foreach (var node in Component.EventGraph.Nodes.Where(node => node.Repeater.HasValue))
        {
            var payloadType = EventGraphModel.RepeaterEventType(Component, node.Key);
            if (payloadType == null) continue;
            var variable = $"eventRepeater{repeaters.Count}";
            var eventType = EventGraphModel.PayloadTypeName(payloadType.FullName);
            Writer.AddLine($"var {variable} = new global::TypeOEngine.Typedeaf.Core.Engine.Events.EventRepeater<{eventType}>(Events, global::TypeOEngine.Typedeaf.Core.Engine.Events.EventRepeaterMode.{node.Repeater}, {Literal(node.RepeaterOutput)});");
            repeaters.Add(node.Key, variable);
        }

        foreach (var connection in Component.EventGraph.Connections)
        {
            var targetIsRepeater = repeaters.TryGetValue(connection.Target, out var repeaterTarget);
            var target = targetIsRepeater ? repeaterTarget : Reference(connection.Target);
            var call = targetIsRepeater
                ? $"{target}.AcceptEvent({Literal(connection.Input)}, e);"
                : connection.Input != null
                    ? $"{target}.Events.HandleInput({Literal(connection.Input)}, e);"
                    : connection.Target == EventGraph.SelfKey
                        ? $"{connection.Handler}(e);"
                        : $"{connection.Handler}({target}, e);";
            var eventType = EventGraphModel.PayloadTypeName(connection.EventType);
            var signal = EventGraphModel.ResolveSignal(Component, connection, Project);
            var signalName = Literal(signal.Name);
            var alias = connection.SourceAlias ?? Component.EventGraph.GetNode(connection.Source)?.SignalAliases?
                .GetValueOrDefault(EventGraphModel.SignalKey(signal));
            if (!string.IsNullOrWhiteSpace(alias))
            {
                var source = EventGraphModel.FindComponent(Component, connection.Source);
                if (source?.Template is not IServiceEventFilter filter || !filter.SupportsAliasFilter(signal.Name))
                    throw new InvalidOperationException($"Event signal '{signal.Name}' does not support an alias filter.");
                call = $"if ({filter.AliasFilterCode(signal.Name, Reference(connection.Source), "e", alias)}) {{ {call} }}";
            }
            if (repeaters.TryGetValue(connection.Source, out var repeaterSource))
                Writer.AddLine($"{repeaterSource}.Repeated += e => {{ {call} }};");
            else if (connection.Source == EventGraph.GlobalKey)
                Writer.AddLine($"Events.SubscribeGlobal<{eventType}>({signalName}, e => {{ {call} }});");
            else
                Writer.AddLine($"Events.SubscribeTo<{eventType}>({Reference(connection.Source)}.Events.GetSignal<{eventType}>({signalName}), e => {{ {call} }});");
        }
    }

    private static string Literal(string value) => System.Text.Json.JsonSerializer.Serialize(value);
}
