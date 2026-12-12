using System.Collections.Concurrent;
using System.Text.Json;
using TypeD.Helpers;
using TypeD.Models.Data;
using TypeD.Models.Data.Hooks;
using TypeD.Models.Data.SaveContexts;
using TypeD.Models.Interfaces;
using TypeD.Models.Providers.Interfaces;
using TypeD.View.TreeNodes;
using TypeDCore.Models.Data;
using TypeOEngine.Typedeaf.Core.Entities;

namespace TypeDCore.Models;

internal sealed class EntityDataTemplateModel : IDisposable
{
    internal const string LinkProperty = "$TypeD.EntityDataTemplate";
    private const string FileName = "entity-data-templates.json";
    private readonly Project _project;
    private readonly IPropertyModel _properties;
    private readonly ISaveModel _save;
    private readonly IProjectModel _projects;
    private readonly IHookModel _hooks;
    private readonly ICommandHistoryModel _history;
    private readonly INodeSelectionModel _selection;
    private readonly IComponentProvider _provider;
    private readonly List<EntityDataTemplate> _templates;
    private readonly ConcurrentDictionary<string, Component> _openRoots = new(StringComparer.Ordinal);
    private EditorDataSaveContext _observedSaveContext;
    private long _observedRevision;

    internal event Action Changed;

    internal EntityDataTemplateModel(Project project, IResourceModel resources)
    {
        _project = project;
        _properties = resources.Get<IPropertyModel>();
        _save = resources.Get<ISaveModel>();
        _projects = resources.Get<IProjectModel>();
        _hooks = resources.Get<IHookModel>();
        _history = resources.Get<ICommandHistoryModel>();
        _selection = resources.Get<INodeSelectionModel>();
        _provider = resources.Get<IComponentProvider>();
        var path = EditorDataSaveContext.GetPath(project, FileName);
        var pendingContext = _save.SaveContextExists<EditorDataSaveContext>()
            ? _save.GetSaveContext<EditorDataSaveContext>() : null;
        if (pendingContext != null && pendingContext.TryGet(FileName, out var pending))
        {
            _templates = pending.Deserialize<List<EntityDataTemplate>>(JSON.CreateOptions())
                ?? throw new InvalidDataException("The pending EntityData template document is empty.");
            _observedSaveContext = pendingContext;
            _observedRevision = pendingContext.Revision;
        }
        else if (File.Exists(path))
            _templates = JSON.Deserialize<List<EntityDataTemplate>>(path)
                ?? throw new InvalidDataException("The EntityData template document is empty.");
        else
            _templates = new();
        if (_templates.Any(template => template == null || string.IsNullOrWhiteSpace(template.Id) || string.IsNullOrWhiteSpace(template.Name)
            || string.IsNullOrWhiteSpace(template.Type) || template.Values == null)
            || _templates.Select(template => template.Id).Distinct(StringComparer.Ordinal).Count() != _templates.Count
            || _templates.GroupBy(template => template.Type, StringComparer.Ordinal).Any(group =>
                group.Select(template => template.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() != group.Count()))
            throw new InvalidDataException("The EntityData template file contains invalid or duplicate templates.");
        _hooks.AddHook<OpenComponentHook>(Opened);
        _hooks.AddHook<CloseComponentHook>(Closed);
        _hooks.AddHook<ComponentFocusHook>(Focused);
        _history.HistoryChanged += HistoryChanged;
    }

    public void Dispose()
    {
        _hooks.RemoveHook<OpenComponentHook>(Opened);
        _hooks.RemoveHook<CloseComponentHook>(Closed);
        _hooks.RemoveHook<ComponentFocusHook>(Focused);
        _history.HistoryChanged -= HistoryChanged;
        _openRoots.Clear();
    }

    private void HistoryChanged(object sender, EventArgs args)
    {
        if (!_save.SaveContextExists<EditorDataSaveContext>())
            return;
        var context = _save.GetSaveContext<EditorDataSaveContext>();
        if ((ReferenceEquals(context, _observedSaveContext) && context.Revision == _observedRevision)
            || !context.TryGet(FileName, out var pending))
            return;
        _observedSaveContext = context;
        _observedRevision = context.Revision;
        if (JsonElement.DeepEquals(pending, JsonSerializer.SerializeToElement(_templates, JSON.CreateOptions())))
            return;
        var saved = pending.Deserialize<List<EntityDataTemplate>>(JSON.CreateOptions())
            ?? throw new InvalidDataException("The pending EntityData template document is empty.");
        var existing = _templates.ToDictionary(template => template.Id, StringComparer.Ordinal);
        var merged = new List<EntityDataTemplate>();
        foreach (var item in saved)
        {
            if (!existing.TryGetValue(item.Id, out var current))
                current = item;
            else
            {
                current.Name = item.Name;
                current.Type = item.Type;
                current.Values = item.Values;
            }
            merged.Add(current);
        }
        _templates.Clear();
        _templates.AddRange(merged);
        Changed?.Invoke();
    }

    private void Opened(OpenComponentHook hook)
    {
        if (ReferenceEquals(hook.Project, _project) && hook.Component != null)
            _openRoots[hook.Component.FullName] = hook.Component;
    }

    private void Closed(CloseComponentHook hook)
    {
        if (ReferenceEquals(hook.Project, _project) && hook.Component != null
            && _openRoots.TryGetValue(hook.Component.FullName, out var current)
            && ReferenceEquals(current, hook.Component))
            _openRoots.TryRemove(hook.Component.FullName, out _);
    }

    private void Focused(ComponentFocusHook hook)
    {
        if (hook.Root && ReferenceEquals(hook.Project, _project) && hook.Component != null)
            _openRoots[hook.Component.FullName] = hook.Component;
    }

    internal static void AddEditorProperty(ExtractPropertiesHook hook)
    {
        if (!hook.Component.IsBasedOn(typeof(EntityData)))
            return;

        hook.Component.EditorPropertyReadOnly = (component, property) =>
            property.Name != LinkProperty && property.Name != "ID" && property.Name != "Name"
            && !property.Hidden && !string.IsNullOrEmpty(component.Properties
                .FirstOrDefault(candidate => candidate.Name == LinkProperty)?.Value as string);
        hook.Properties.Add(new Property
        {
            Name = LinkProperty,
            Type = typeof(string),
            Hidden = true,
            GenerateCode = false,
            FromComponent = hook.Component
        });
    }

    internal IReadOnlyList<EntityDataTemplate> ForType(string type) =>
        _templates.Where(template => template.Type == type)
            .OrderBy(template => template.Name, StringComparer.OrdinalIgnoreCase).ToList();

    internal void ValidateTypeRename(string oldType, string newType)
    {
        if (oldType == newType) return;
        var names = _templates.Where(template => template.Type == newType)
            .Select(template => template.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (_templates.Any(template => template.Type == oldType && names.Contains(template.Name)))
            throw new InvalidOperationException($"Templates for '{newType}' already contain a matching name.");
    }

    internal void RenameType(string oldType, string newType)
    {
        ValidateTypeRename(oldType, newType);
        var affected = _templates.Where(template => template.Type == oldType).ToList();
        if (affected.Count == 0 || oldType == newType) return;
        foreach (var template in affected) template.Type = newType;
        SaveTemplates();
        Changed?.Invoke();
    }

    internal EntityDataTemplate Linked(Component data) =>
        _templates.FirstOrDefault(template => template.Id == LinkId(data) && template.Type == data.FullName);

    internal static string LinkId(Component data) =>
        data.Properties.FirstOrDefault(property => property.Name == LinkProperty)?.Value as string;

    internal static bool IsDataField(Property property) =>
        !property.Hidden && property.Type != null && property.Name != "ID" && property.Name != "Name";

    internal EntityDataTemplate Create(Component type)
    {
        ArgumentNullException.ThrowIfNull(type);
        var existing = ForType(type.FullName);
        var name = "New template";
        for (var index = 2; existing.Any(template => string.Equals(template.Name, name, StringComparison.OrdinalIgnoreCase)); index++)
            name = $"New template {index}";
        var template = new EntityDataTemplate
        {
            Id = Guid.NewGuid().ToString(),
            Name = name,
            Type = type.FullName,
            Values = type.Properties.Where(IsDataField).Where(property => !property.ReadOnly)
                .ToDictionary(property => property.Name, property => Serialize(property, property.Value))
        };
        void Add() { _templates.Add(template); SaveTemplates(); Changed?.Invoke(); }
        void Remove() { _templates.Remove(template); SaveTemplates(); Changed?.Invoke(); }
        Add();
        _history.Record("Add data template", $"Added {name}.", Remove, Add);
        return template;
    }

    internal bool Rename(EntityDataTemplate template, string name)
    {
        name = name?.Trim();
        if (string.IsNullOrEmpty(name) || _templates.Any(other => !ReferenceEquals(other, template)
            && other.Type == template.Type && string.Equals(other.Name, name, StringComparison.OrdinalIgnoreCase)))
            return false;
        if (template.Name == name)
            return true;
        var previous = template.Name;
        void Set(string value) { template.Name = value; SaveTemplates(); Changed?.Invoke(); }
        Set(name);
        _history.Record("Rename data template", $"Renamed {previous} to {name}.", () => Set(previous), () => Set(name));
        return true;
    }

    internal Component CreateEditor(EntityDataTemplate template, Component definition)
    {
        var editor = new Component
        {
            ClassName = definition.ClassName,
            Namespace = definition.Namespace,
            BaseInheritedComponent = definition.BaseInheritedComponent,
            Children = definition.Children,
            Properties = definition.Properties.Select(property => new Property(property)).ToList()
        };
        foreach (var property in editor.Properties.Where(IsDataField))
        {
            if (template.Values.TryGetValue(property.Name, out var value))
                property.Value = Deserialize(property, value);
            else
                property.Value = Deserialize(property, Serialize(property, property.Value));
        }
        return editor;
    }

    internal void Update(EntityDataTemplate template, Property editorProperty, object value)
    {
        if (editorProperty.ReadOnly || !IsDataField(editorProperty))
            throw new InvalidOperationException($"Property '{editorProperty.Name}' cannot be edited in a template.");
        var next = Serialize(editorProperty, value);
        var hadPrevious = template.Values.TryGetValue(editorProperty.Name, out var previous);
        var oldEditorValue = Serialize(editorProperty, editorProperty.Value);
        var changes = new List<Change>();
        foreach (var component in LinkedInstances(template))
        {
            var property = component.Properties.FirstOrDefault(item =>
                item.Name == editorProperty.Name && item.Type == editorProperty.Type);
            if (property == null || property.ReadOnly || component.ReadOnly)
                throw new InvalidOperationException($"Linked instance '{component.Name}' cannot update property '{editorProperty.Name}'.");
            _ = Deserialize(property, next);
            changes.Add(IsInheritedLink(component, template.Id)
                ? InheritedChange(component, property, next)
                : new Change(component, property, Serialize(property, property.Value), next));
        }

        void Apply(bool forward)
        {
            ApplyChanges(changes, forward);
            if (forward) template.Values[editorProperty.Name] = next;
            else if (hadPrevious) template.Values[editorProperty.Name] = previous;
            else template.Values.Remove(editorProperty.Name);
            editorProperty.Value = Deserialize(editorProperty, forward ? next : oldEditorValue);
            SaveTemplates();
        }
        Apply(true);
        _history.Record("Edit data template", $"Changed {template.Name}.{editorProperty.Name}.",
            () => { Apply(false); Changed?.Invoke(); }, () => { Apply(true); Changed?.Invoke(); });
    }

    internal void SetTemplate(Component data, EntityDataTemplate template)
    {
        if (data == null || data.ReadOnly || data.Removed || data.ParentComponent == null
            || !data.IsBasedOn(typeof(EntityData)) || !data.ParentComponent.IsBasedOn(typeof(Entity))
            || (template != null && template.Type != data.FullName))
            throw new InvalidOperationException("The selected EntityData instance cannot use this template.");
        var link = data.Properties.FirstOrDefault(property => property.Name == LinkProperty)
            ?? throw new InvalidOperationException("The selected EntityData instance has no template metadata.");
        var changes = new List<Change> { new(data, link, Serialize(link, link.Value), Serialize(link, template?.Id)) };
        if (template != null)
        {
            Component definition = null;
            foreach (var property in data.Properties.Where(IsDataField).Where(property => !property.ReadOnly))
            {
                if (!template.Values.TryGetValue(property.Name, out var value))
                {
                    definition ??= _provider.Load(_project, data.FullName)
                        ?? throw new InvalidOperationException($"The definition for '{data.FullName}' could not be loaded.");
                    var defaultProperty = definition.Properties.FirstOrDefault(candidate =>
                        candidate.Name == property.Name && candidate.Type == property.Type)
                        ?? throw new InvalidOperationException($"Property '{property.Name}' is missing from '{data.FullName}'.");
                    value = Serialize(defaultProperty, defaultProperty.Value);
                }
                _ = Deserialize(property, value);
                changes.Add(new Change(data, property, Serialize(property, property.Value), value));
            }
        }
        foreach (var copy in InheritedCopies(data))
        {
            if (!IsInheritedLink(copy, link.Value as string))
                continue;
            foreach (var sourceChange in changes.Where(change => ReferenceEquals(change.Component, data)).ToList())
            {
                var property = copy.Properties.FirstOrDefault(candidate => candidate.Name == sourceChange.Property.Name
                    && candidate.Type == sourceChange.Property.Type);
                if (property == null || property.ReadOnly || copy.ReadOnly)
                    throw new InvalidOperationException($"Inherited instance '{copy.Name}' cannot update property '{sourceChange.Property.Name}'.");
                changes.Add(InheritedChange(copy, property, sourceChange.Next));
            }
        }
        void Apply(bool forward)
        {
            foreach (var component in ApplyChanges(changes, forward).Distinct<Component>(ReferenceEqualityComparer.Instance))
                _hooks.Shoot(new ComponentPropertiesChangedHook { Component = component });
            Changed?.Invoke();
        }
        Apply(true);
        _history.Record("Set data template", template == null ? "Unlinked data template." : $"Applied {template.Name}.",
            () => Apply(false), () => Apply(true));
    }

    private sealed class Change
    {
        internal Component Component { get; }
        internal Property Property { get; }
        internal JsonElement Previous { get; }
        internal JsonElement Next { get; }
        internal JsonElement? PreviousBaseline { get; }
        internal JsonElement? NextBaseline { get; }
        internal Component Root { get; }
        internal IReadOnlyList<(string Id, string Type, string Name)> Path { get; }

        internal Change(Component component, Property property, JsonElement previous, JsonElement next,
            JsonElement? previousBaseline = null, JsonElement? nextBaseline = null)
        {
            Component = component;
            Property = property;
            Previous = previous;
            Next = next;
            PreviousBaseline = previousBaseline;
            NextBaseline = nextBaseline;
            var path = new Stack<(string, string, string)>();
            var root = component;
            while (root.ParentComponent != null)
            {
                path.Push((root.ID, root.FullName, root.Name));
                root = root.ParentComponent;
            }
            Root = root;
            Path = path.ToList();
        }
    }

    private List<Component> ApplyChanges(IEnumerable<Change> changes, bool forward)
    {
        var all = changes.ToList();
        var currentRoots = CurrentRoots();
        var resolved = all.Select(change =>
        {
            var component = Resolve(change, currentRoots);
            var property = component.Properties.FirstOrDefault(candidate =>
                candidate.Name == change.Property.Name && candidate.Type == change.Property.Type)
                ?? throw new InvalidOperationException($"Property '{change.Property.Name}' is no longer available on '{component.Name}'.");
            if (component.ReadOnly || property.ReadOnly)
                throw new InvalidOperationException($"Property '{property.Name}' is read-only on '{component.Name}'.");
            var baseline = change.PreviousBaseline.HasValue
                ? component.OveriddenProperties.FirstOrDefault(candidate =>
                    candidate.Name == property.Name && candidate.Type == property.Type)
                    ?? throw new InvalidOperationException($"The inherited value of '{property.Name}' is no longer available.")
                : null;
            return (Component: component, Property: property,
                Value: Deserialize(property, forward ? change.Next : change.Previous), Baseline: baseline,
                BaselineValue: baseline == null ? null : Deserialize(baseline,
                    forward ? change.NextBaseline.Value : change.PreviousBaseline.Value));
        }).ToList();
        var roots = new HashSet<Component>(ReferenceEqualityComparer.Instance);
        foreach (var change in resolved)
        {
            var root = change.Component;
            while (root.ParentComponent != null) root = root.ParentComponent;
            roots.Add(root);
        }
        var context = _save.GetSaveContext<ComponentSaveContext>(_project);
        foreach (var root in roots)
        {
            var old = context.Components.FirstOrDefault(component => component.FullName == root.FullName);
            if (old != null && !ReferenceEquals(old, root))
                throw new InvalidOperationException($"Multiple editable copies of '{root.FullName}' are open.");
        }
        foreach (var change in resolved)
        {
            if (change.Baseline != null) change.Baseline.Value = change.BaselineValue;
            change.Property.Value = change.Value;
            _hooks.Shoot(new PropertyChangedHook { Component = change.Component, Property = change.Property });
        }
        foreach (var root in roots)
        {
            var old = context.Components.FirstOrDefault(component => component.FullName == root.FullName);
            if (old == null) context.Components.Add(root);
            _projects.SaveCode(root.Template.Code);
        }
        if (roots.Count > 0) _save.AddSave<ComponentSaveContext>();
        return resolved.Select(change => change.Component).ToList();
    }

    private Change InheritedChange(Component component, Property property, JsonElement next)
    {
        var baseline = component.OveriddenProperties.FirstOrDefault(candidate =>
            candidate.Name == property.Name && candidate.Type == property.Type)
            ?? throw new InvalidOperationException($"The inherited value of '{property.Name}' is missing from '{component.Name}'.");
        _ = Deserialize(property, next);
        _ = Deserialize(baseline, next);
        return new Change(component, property, Serialize(property, property.Value), next,
            Serialize(baseline, baseline.Value), next);
    }

    private static bool IsInheritedLink(Component component, string linkId)
    {
        var link = component.Properties.FirstOrDefault(property => property.Name == LinkProperty);
        var baseline = component.OveriddenProperties.FirstOrDefault(property => property.Name == LinkProperty);
        return link != null && baseline != null && Equals(link.Value, linkId) && Equals(baseline.Value, linkId);
    }

    private IEnumerable<Component> InheritedCopies(Component source)
    {
        var path = new Stack<(string Id, string Type)>();
        var sourceRoot = source;
        while (sourceRoot.ParentComponent != null)
        {
            path.Push((sourceRoot.ID, sourceRoot.FullName));
            sourceRoot = sourceRoot.ParentComponent;
        }
        foreach (var root in CurrentRoots().Values.Where(root => !ReferenceEquals(root, sourceRoot)))
        {
            foreach (var ancestor in Descendants(root).Where(candidate => candidate.FullName == sourceRoot.FullName))
            {
                var current = ancestor;
                foreach (var step in path)
                {
                    if (string.IsNullOrEmpty(step.Id))
                        throw new InvalidOperationException($"A node in '{sourceRoot.FullName}' has no stable ID.");
                    var matches = current.Children.Where(child => !child.Removed && child.ID == step.Id
                        && child.FullName == step.Type).ToList();
                    if (matches.Count > 1)
                        throw new InvalidOperationException($"Duplicate node IDs were found in '{root.FullName}'.");
                    current = matches.SingleOrDefault();
                    if (current == null) break;
                }
                if (current != null) yield return current;
            }
        }
    }

    private IEnumerable<Component> LinkedInstances(EntityDataTemplate template)
    {
        return CurrentRoots().Values.SelectMany(Descendants)
            .Where(component => !component.Removed && component.FullName == template.Type
                && LinkId(component) == template.Id);
    }

    private Dictionary<string, Component> CurrentRoots()
    {
        var roots = Components(_project.ComponentTree.Nodes).ToDictionary(component => component.FullName, StringComparer.Ordinal);
        if (_save.SaveContextExists<ComponentSaveContext>())
            foreach (var component in _save.GetSaveContext<ComponentSaveContext>(_project).Components)
                roots[component.FullName] = component;
        foreach (var entry in _openRoots)
            roots[entry.Key] = entry.Value;
        if (ReferenceEquals(_selection.Project, _project) && _selection.OpenedComponent != null)
            roots[_selection.OpenedComponent.FullName] = _selection.OpenedComponent;
        return roots;
    }

    private static Component Resolve(Change change, Dictionary<string, Component> roots)
    {
        if (!roots.TryGetValue(change.Root.FullName, out var current))
            throw new InvalidOperationException($"Component '{change.Root.FullName}' is no longer available.");
        if (ReferenceEquals(change.Root, current))
        {
            var ancestor = change.Component;
            while (ancestor.ParentComponent != null && ancestor.ParentComponent.Children.Contains(ancestor))
                ancestor = ancestor.ParentComponent;
            if (ReferenceEquals(ancestor, current))
                return change.Component;
        }
        foreach (var step in change.Path)
        {
            if (string.IsNullOrEmpty(step.Id))
                throw new InvalidOperationException($"A node in '{change.Root.FullName}' has no stable ID.");
            var matches = current.Children.Where(child => child.ID == step.Id && child.FullName == step.Type).ToList();
            if (matches.Count != 1)
                throw new InvalidOperationException($"The instance '{step.Name}' could not be located in '{change.Root.FullName}'.");
            current = matches[0];
        }
        return current;
    }

    private static IEnumerable<Component> Components(IEnumerable<Node> nodes)
    {
        foreach (var node in nodes)
        {
            if (node.Item is Component component) yield return component;
            foreach (var nested in Components(node.Nodes)) yield return nested;
        }
    }

    private static IEnumerable<Component> Descendants(Component root)
    {
        foreach (var child in root.Children.Where(child => !child.Removed))
        {
            yield return child;
            foreach (var descendant in Descendants(child)) yield return descendant;
        }
    }

    private Type StoredType(Property property)
    {
        var definition = _properties.Get(property.Type);
        return definition != null && definition.ValueType != definition.Type ? definition.ValueType : property.Type;
    }

    private JsonElement Serialize(Property property, object value) =>
        JsonSerializer.SerializeToElement(value, StoredType(property), JSON.CreateOptions());

    private object Deserialize(Property property, JsonElement value) =>
        value.Deserialize(StoredType(property), JSON.CreateOptions(web: true));

    private void SaveTemplates()
    {
        var value = JsonSerializer.SerializeToElement(_templates, JSON.CreateOptions());
        var context = _save.GetSaveContext<EditorDataSaveContext>();
        context.Set(FileName, value);
        _observedSaveContext = context;
        _observedRevision = context.Revision;
        _save.AddSave<EditorDataSaveContext>();
    }
}
