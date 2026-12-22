using TypeD.Models.Data;
using TypeD.Models.Interfaces;
using TypeD.Models.Providers.Interfaces;
using TypeDCore.Code;
using TypeDCore.Models.Data.Hooks;
using TypeOEngine.Typedeaf.Core.Engine.Events;
using TypeOEngine.Typedeaf.Core.Entities.Drawables;

namespace TypeDCore.ViewModel.Panels;

internal sealed class TimelineEventContracts(Project project, IResourceModel resources)
{
    private IComponentProvider Provider => resources.Get<IComponentProvider>();

    internal sealed record Change(Component Component, EventGraph Before, EventGraph After);

    internal List<Change> Prepare(Component animation, AnimationClip before, AnimationClip after)
    {
        var oldNames = Names(before);
        var newNames = Names(after);
        var added = newNames.Except(oldNames, StringComparer.Ordinal).ToHashSet(StringComparer.Ordinal);
        var removed = oldNames.Except(newNames, StringComparer.Ordinal).ToHashSet(StringComparer.Ordinal);
        if (added.Count == 0 && removed.Count == 0) return new();

        var currentRoot = animation;
        while (currentRoot.ParentComponent != null) currentRoot = currentRoot.ParentComponent;
        var roots = Provider.ListAll(project).Where(root => root.FullName != currentRoot.FullName).ToList();
        roots.Add(currentRoot);
        var definition = roots.FirstOrDefault(root => root.FullName == animation.FullName)
            ?? Provider.Load(project, animation.FullName)
            ?? throw new InvalidOperationException("The animation component definition could not be found.");
        if (definition.ReadOnly || definition.Template?.Code is not EventComponentCode)
            return PrepareInstance(animation, currentRoot, added, removed);
        if (roots.All(root => root.FullName != definition.FullName)) roots.Add(definition);

        var beforeGraph = new EventGraph(definition.EventGraph);
        var updated = new EventGraph(beforeGraph);
        foreach (var name in added)
        {
            var existing = updated.Emitters.FirstOrDefault(port => port.Name == name);
            if (existing != null)
            {
                if (!existing.TimelineOwned || existing.EventType != typeof(TypeOEvent).FullName)
                    throw new InvalidOperationException($"Event '{name}' is already declared outside the timeline.");
                continue;
            }
            updated.Emitters.Add(new EventGraphPort
            {
                Name = name, EventType = typeof(TypeOEvent).FullName, TimelineOwned = true
            });
        }

        foreach (var root in roots)
            foreach (var (_, node) in EventGraphModel.Components(root))
            {
                if (!IsType(node, definition.FullName)) continue;
                var clip = ReferenceEquals(node, animation) ? after :
                    node.Properties.FirstOrDefault(property => property.Name == "Clip")?.Value as AnimationClip;
                if (clip != null) removed.ExceptWith(Names(clip));
            }
        removed.IntersectWith(beforeGraph.Emitters.Where(port => port.TimelineOwned).Select(port => port.Name));
        updated.Emitters.RemoveAll(port => port.TimelineOwned && removed.Contains(port.Name));
        definition.EventGraph = updated;
        try { EventGraphModel.ValidatePorts(definition, project); }
        finally { definition.EventGraph = beforeGraph; }

        var result = new List<Change> { new(definition, beforeGraph, updated) };
        if (removed.Count == 0) return result;
        foreach (var root in roots)
        {
            var change = result.FirstOrDefault(item => ReferenceEquals(item.Component, root));
            var graph = change?.After ?? new EventGraph(root.EventGraph);
            var count = graph.Connections.RemoveAll(connection =>
                connection.EventType == typeof(TypeOEvent).FullName
                && EventGraphModel.FindComponent(root, connection.Source) is { } source
                && IsType(source, definition.FullName)
                && removed.Contains(connection.Signal ?? EventGraphModel.ResolveSignal(root, connection, project).Name));
            if (count == 0 || change != null) continue;
            if (root.ReadOnly) throw new InvalidOperationException($"Cannot remove event connections from read-only component '{root.FullName}'.");
            result.Add(new Change(root, new EventGraph(root.EventGraph), graph));
        }
        return result;
    }

    private List<Change> PrepareInstance(Component animation, Component root, HashSet<string> added, HashSet<string> removed)
    {
        if (ReferenceEquals(animation, root) || root.ReadOnly || root.Template?.Code is not EventComponentCode)
            throw new InvalidOperationException("Timeline events require an editable component containing the animation instance.");
        var key = EventGraphModel.Components(root).FirstOrDefault(node => ReferenceEquals(node.Component, animation)).Key;
        if (string.IsNullOrEmpty(key))
            throw new InvalidOperationException("The animation instance is not in the edited component.");
        var existing = EventGraphModel.Signals(root, key, project).Select(signal => signal.Name).ToHashSet(StringComparer.Ordinal);
        foreach (var name in added)
            if (existing.Contains(name))
                throw new InvalidOperationException($"Event '{name}' is already declared on this animation.");
        var before = new EventGraph(root.EventGraph);
        var after = new EventGraph(before);
        after.Connections.RemoveAll(connection =>
            connection.Source == key && connection.EventType == typeof(TypeOEvent).FullName
            && removed.Contains(connection.Signal ?? EventGraphModel.ResolveSignal(root, connection, project).Name));
        return new List<Change> { new(root, before, after) };
    }

    internal void Apply(IEnumerable<Change> changes, bool after)
    {
        foreach (var change in changes)
            change.Component.EventGraph = new EventGraph(after ? change.After : change.Before);
    }

    internal void Save(IEnumerable<Change> changes)
    {
        foreach (var change in changes)
        {
            Provider.Save(project, change.Component);
            resources.Get<IProjectModel>().SaveCode(change.Component.Template.Code);
            resources.Get<IHookModel>().Shoot(new EventGraphChangedHook { Component = change.Component });
        }
    }

    private static HashSet<string> Names(AnimationClip clip) => clip.Layers
        .SelectMany(layer => layer.Events).Select(marker => marker.Name).ToHashSet(StringComparer.Ordinal);

    private static bool IsType(Component component, string fullName)
    {
        for (var current = component; current != null; current = current.BaseInheritedComponent)
            if (current.FullName == fullName) return true;
        return false;
    }
}
