using System.Text.Json;
using Avalonia.Threading;
using TypeD.Models.Data;
using TypeD.Models.Data.Hooks;
using TypeD.Models.Interfaces;
using TypeD.Models.Providers.Interfaces;
using TypeDCore.Models.Data.Hooks;
using TypeOEngine.Typedeaf.Core;
using TypeOEngine.Typedeaf.Core.Entities;
using TypeOEngine.Typedeaf.Core.Entities.Drawables;
using TypeOEngine.Typedeaf.Core.Entities.Interfaces;

namespace TypeDCore.ViewModel.Panels;

internal sealed class TimelineAnimationBinding : IDisposable
{
    private sealed record CommandContext(Component Animation);

    private readonly Project _project;
    private readonly TimelinePanelViewModel _model;
    private readonly IHookModel _hooks;
    private readonly IEditorCommandRegistry _commands;
    private readonly ILogModel _log;
    private readonly INodeSelectionModel _selection;
    private readonly IResourceModel _resources;
    private readonly TimelineEventContracts _eventContracts;
    private readonly Func<bool> _canUseShortcuts;
    private readonly List<IDisposable> _commandRegistrations = new();
    private readonly Action<CommandPaletteContextHook> _captureCommandContext;
    private Component _animation;
    private bool _editing;
    private bool _disposed;
    private bool _loading;
    private bool _previewEnabled;

    internal TimelineAnimationBinding(Project project, IResourceModel resources, TimelinePanelViewModel model, Func<bool> canUseShortcuts)
    {
        _project = project;
        _resources = resources;
        _eventContracts = new TimelineEventContracts(project, resources);
        _model = model;
        _hooks = resources.Get<IHookModel>();
        _commands = resources.Get<IEditorCommandRegistry>();
        _log = resources.Get<ILogModel>();
        _canUseShortcuts = canUseShortcuts;
        _model.CapturePose = Capture;
        _model.Edited += Save;
        _model.Changed += Preview;
        _model.PreviewEvents += EmitPreviewEvents;
        _hooks.AddHook<ComponentFocusHook>(Focused);
        _hooks.AddHook<OpenComponentHook>(Opened);
        _hooks.AddHook<CloseComponentHook>(Closed);
        _hooks.AddHook<PropertyChangedHook>(PropertyChanged);
        _hooks.AddHook<ComponentAddedHook>(Added);
        _hooks.AddHook<ComponentRemovedHook>(Removed);
        _hooks.AddHook<ComponentRemovedStateChangedHook>(RemovedStateChanged);
        _hooks.AddHook<TypeOObjectAddedToViewHook>(ObjectAdded);
        _hooks.AddHook<ViewerUnloadedHook>(ViewerUnloaded);
        _selection = resources.Get<INodeSelectionModel>();
        if (ReferenceEquals(_selection.Project, project)) Bind(_selection.SelectedNode ?? _selection.OpenedComponent);
        _captureCommandContext = CaptureCommandContext;
        _hooks.AddHook(_captureCommandContext);
        _commandRegistrations.Add(_commands.Register(
            "timeline.add-keyframe", "Add keyframe",
            "Record the selected animation layer at the current timeline frame.",
            "global", "Ctrl+Space", _ => TryEdit(_model.AddKeyframe),
            context => CanExecuteTimelineCommand(context) && _model.HasSelectedLayer && !_animation.ReadOnly,
            GetCommandContext));
        _commandRegistrations.Add(_commands.Register(
            "timeline.previous-frame", "Previous timeline frame",
            "Pause the timeline and step backward one frame.",
            "global", "Ctrl+Left", _ => TryEdit(() => _model.Step(-1)),
            CanExecuteTimelineCommand, GetCommandContext));
        _commandRegistrations.Add(_commands.Register(
            "timeline.next-frame", "Next timeline frame",
            "Pause the timeline and step forward one frame.",
            "global", "Ctrl+Right", _ => TryEdit(() => _model.Step(1)),
            CanExecuteTimelineCommand, GetCommandContext));
    }

    public void Dispose()
    {
        ReleasePreview();
        _disposed = true;
        foreach (var registration in _commandRegistrations) registration.Dispose();
        _commandRegistrations.Clear();
        _hooks.RemoveHook(_captureCommandContext);
        _model.Edited -= Save;
        _model.Changed -= Preview;
        _model.PreviewEvents -= EmitPreviewEvents;
        _model.CapturePose = null;
        _hooks.RemoveHook<ComponentFocusHook>(Focused);
        _hooks.RemoveHook<OpenComponentHook>(Opened);
        _hooks.RemoveHook<CloseComponentHook>(Closed);
        _hooks.RemoveHook<PropertyChangedHook>(PropertyChanged);
        _hooks.RemoveHook<ComponentAddedHook>(Added);
        _hooks.RemoveHook<ComponentRemovedHook>(Removed);
        _hooks.RemoveHook<ComponentRemovedStateChangedHook>(RemovedStateChanged);
        _hooks.RemoveHook<TypeOObjectAddedToViewHook>(ObjectAdded);
        _hooks.RemoveHook<ViewerUnloadedHook>(ViewerUnloaded);
    }

    private object GetCommandContext() => _canUseShortcuts() && HasAnimationSelection()
        ? new CommandContext(_animation) : null;

    private bool HasAnimationSelection() => !_disposed && _animation is { Removed: false }
        && ReferenceEquals(_selection.Project, _project)
        && ReferenceEquals(FindAnimation(_selection.SelectedNode ?? _selection.OpenedComponent), _animation);

    private bool CanExecuteTimelineCommand(object context) => _previewEnabled && HasAnimationSelection()
        && context is CommandContext captured && ReferenceEquals(captured.Animation, _animation);

    private void CaptureCommandContext(CommandPaletteContextHook hook)
    {
        var context = GetCommandContext();
        hook.Parameters["timeline.add-keyframe"] = context;
        hook.Parameters["timeline.previous-frame"] = context;
        hook.Parameters["timeline.next-frame"] = context;
    }

    internal void ReleasePreview()
    {
        if (_animation != null)
        {
            var requestId = Guid.NewGuid();
            _hooks.Shoot(new PropertyPreviewHook { Project = _project, Source = _animation, RequestId = requestId, Active = false });
            _hooks.Shoot(new AnimationPreviewHook { Project = _project, Component = _animation, Frame = null, RequestId = requestId });
        }
    }

    internal void SetPreviewEnabled(bool enabled)
    {
        _previewEnabled = enabled;
        if (enabled) Preview();
        else ReleasePreview();
    }

    internal void FocusTimeline() => _selection.SetNoTreeActive();

    internal void TryEdit(Action edit)
    {
        try { edit(); }
        catch (Exception exception) when (exception is InvalidOperationException or ArgumentException or JsonException or NotSupportedException)
        {
            Report(exception);
        }
    }

    private void OnUI(Action action)
    {
        if (Dispatcher.UIThread.CheckAccess())
        {
            if (!_disposed) TryEdit(action);
        }
        else Dispatcher.UIThread.Post(() => { if (!_disposed) TryEdit(action); });
    }

    private void Focused(ComponentFocusHook hook)
    {
        if (ReferenceEquals(hook.Project, _project)) OnUI(() => Bind(hook.Component));
    }

    private void Opened(OpenComponentHook hook)
    {
        if (ReferenceEquals(hook.Project, _project)) OnUI(() => Bind(hook.Component));
    }

    private void Closed(CloseComponentHook hook)
    {
        if (!ReferenceEquals(hook.Project, _project) || _animation == null) return;
        for (var current = _animation; current != null; current = current.ParentComponent)
            if (ReferenceEquals(current, hook.Component))
            {
                OnUI(() => Bind(null));
                break;
            }
    }

    private void Bind(Component component)
    {
        var selected = component;
        component = FindAnimation(component);
        if (ReferenceEquals(_animation, component))
        {
            if (selected != null && _model.AvailableTargets.Contains(selected)) _model.SelectedTarget = selected;
            return;
        }
        ReleasePreview();
        _animation = component;
        if (_animation == null)
        {
            _model.Unbind();
            _model.Status = "Select an AnimationEntity or one of its children to edit saved animation.";
            return;
        }
        Reload();
        if (_model.AvailableTargets.Contains(selected)) _model.SelectedTarget = selected;
        Preview();
    }

    private static Component FindAnimation(Component component)
    {
        while (component != null && !component.HasInterface(typeof(IAnimationPlayer)))
            component = component.ParentComponent;
        return component;
    }

    private Property ClipProperty() => _animation.Properties.FirstOrDefault(property => property.Name == nameof(IAnimationPlayer.Clip))
        ?? throw new InvalidOperationException("The selected AnimationEntity has no Clip property. Rebuild its component properties.");

    private AnimationClip ReadClip() => ClipProperty().Value switch
    {
        AnimationClip clip => clip,
        null => new AnimationClip(),
        _ => throw new InvalidOperationException("The animation Clip property has an unsupported value type.")
    };

    private void Reload()
    {
        _loading = true;
        try
        {
            var clip = ReadClip();
            var targets = _animation.Children.Where(child => !child.Removed && IsAnimatableChild(child))
                .ToDictionary(child => child.ID, StringComparer.Ordinal);
            _model.LoadClip(clip, targets);
            _model.Status = $"Editing {_animation.Name}. Add layers, assign children and properties, then record poses.";
        }
        finally { _loading = false; }
    }

    private static bool IsAnimatableChild(Component child) => child.IsBasedOn(typeof(Drawable))
        || child.IsBasedOn(typeof(Entity)) || child.IsBasedOn(typeof(Logic)) || child.IsBasedOn(typeof(EntityData));

    private void Save()
    {
        if (_animation == null || _loading) return;
        var property = ClipProperty();
        var clip = _model.ExportClip();
        var previous = ReadClip();
        _editing = true;
        try
        {
            var changes = _eventContracts.Prepare(_animation, previous, clip);
            if (changes.Count == 0)
            {
                if (!_commands.Execute("component.change-property", new ChangePropertyCommandData
                {
                    Project = _project, Component = _animation, Property = property, Value = clip
                }))
                    throw new InvalidOperationException("The animation is read-only or the property change command is unavailable.");
            }
            else
                SaveWithEvents(_animation, property, previous, clip, changes);
            _model.Status = $"Editing {_animation.Name}. Animation changes participate in project save and undo/redo.";
        }
        catch (Exception exception) when (exception is InvalidOperationException or ArgumentException or JsonException or NotSupportedException)
        {
            Reload();
            Report(exception);
        }
        finally { _editing = false; }
        Preview();
    }

    internal void ValidateEventName(string name)
    {
            if (_animation == null || _animation.ReadOnly || _animation.IsPropertyReadOnly(ClipProperty()))
                throw new InvalidOperationException("The animation is read-only.");
            var clip = _model.ExportClip();
            var layer = _model.Layers.IndexOf(_model.SelectedLayer);
            if (layer < 0) throw new InvalidOperationException("Select an animation layer.");
            clip.Layers[layer].Events.Add(new AnimationEvent { Name = name, Frame = _model.CurrentFrame });
            clip.Validate();
            _eventContracts.Prepare(_animation, ReadClip(), clip);
    }

    private void SaveWithEvents(Component animation, Property property, AnimationClip before, AnimationClip after,
        List<TimelineEventContracts.Change> changes)
    {
            if (animation.ReadOnly || animation.IsPropertyReadOnly(property))
                throw new InvalidOperationException("The animation is read-only.");
            var root = animation;
            while (root.ParentComponent != null) root = root.ParentComponent;
            var provider = _resources.Get<IComponentProvider>();
            var projectModel = _resources.Get<IProjectModel>();
            var history = _resources.Get<ICommandHistoryModel>();
            void Apply(AnimationClip value, bool useAfter)
            {
                _eventContracts.Apply(changes, useAfter);
                property.Value = value;
                _hooks.Shoot(new PropertyChangedHook { Component = animation, Property = property });
                provider.Save(_project, root);
                _eventContracts.Save(changes);
                if (changes.All(change => !ReferenceEquals(change.Component, root)))
                    projectModel.SaveCode(root.Template.Code);
            }
            try { Apply(after, true); }
            catch
            {
                Apply(before, false);
                throw;
            }
            history.Record("Edit animation events", $"Edit events in {animation.FullName}",
                () => Apply(before, false), () => Apply(after, true));
    }

    private void Preview()
    {
        if (_animation != null && !_loading && !_disposed && _previewEnabled)
        {
            var requestId = Guid.NewGuid();
            _hooks.Shoot(new PropertyPreviewHook { Project = _project, Source = _animation, RequestId = requestId, Active = true });
            _hooks.Shoot(new AnimationPreviewHook { Project = _project, Component = _animation, Frame = _model.CurrentFrame, RequestId = requestId });
        }
    }

    private void EmitPreviewEvents(IReadOnlyList<string> names)
    {
            if (_animation == null || !_previewEnabled || _disposed) return;
            _hooks.Shoot(new AnimationPreviewHook
            {
                Project = _project, Component = _animation, Frame = _model.CurrentFrame,
                RequestId = Guid.NewGuid(), Events = names
            });
    }

    private void PropertyChanged(PropertyChangedHook hook)
    {
        if (_editing || !ReferenceEquals(hook.Component, _animation) || hook.Property.Name != nameof(IAnimationPlayer.Clip)) return;
        OnUI(() => { Reload(); Preview(); });
    }

    private void ObjectAdded(TypeOObjectAddedToViewHook hook)
    {
        if (ReferenceEquals(hook.Component, _animation)) OnUI(Preview);
    }

    private void ViewerUnloaded(ViewerUnloadedHook hook)
    {
        if (ReferenceEquals(hook.Project, _project)) OnUI(ReleasePreview);
    }

    private void Added(ComponentAddedHook hook) => ChildrenChanged(hook.Parent);
    private void Removed(ComponentRemovedHook hook) => ChildrenChanged(hook.Parent);
    private void RemovedStateChanged(ComponentRemovedStateChangedHook hook) => ChildrenChanged(hook.Parent);

    private void ChildrenChanged(Component parent)
    {
        if (!ReferenceEquals(parent, _animation)) return;
        OnUI(() =>
        {
            var clip = ReadClip().Copy();
            var removed = 0;
            foreach (var layer in clip.Layers)
            {
                foreach (var target in layer.Targets.Where(target =>
                    !_animation.Children.Any(child => child.ID == target.TargetId && !child.Removed)).ToList())
                {
                    layer.Targets.Remove(target);
                    foreach (var pose in layer.Keyframes) pose.TargetValues.Remove(target.TargetId);
                    if (layer.TargetId == target.TargetId) layer.TargetId = "";
                    removed++;
                }
            }
            if (removed > 0)
            {
                _editing = true;
                try
                {
                    if (!_commands.Execute("component.change-property", new ChangePropertyCommandData
                    {
                        Project = _project, Component = _animation, Property = ClipProperty(), Value = clip
                    })) throw new InvalidOperationException("Could not remove deleted children from animation layers.");
                }
                finally { _editing = false; }
            }
            Reload();
            Preview();
        });
    }

    private static Dictionary<string, JsonElement> Capture(Component target, IReadOnlySet<string> selected)
    {
        return target.Properties.Where(property => selected.Contains(property.Name) && TimelinePanelViewModel.CanAnimateProperty(property))
            .ToDictionary(property => property.Name,
                property => JsonSerializer.SerializeToElement(property.Value, AnimationClip.SerializationOptions), StringComparer.Ordinal);
    }

    private void Report(Exception exception)
    {
        _log.Log($"Timeline animation operation failed: {exception}");
        _model.Status = $"Animation error: {exception.Message}";
    }
}
