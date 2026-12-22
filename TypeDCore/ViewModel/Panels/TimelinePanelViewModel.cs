using System.Collections.ObjectModel;
using System.Text.Json;
using TypeD.Models.Data;
using TypeD.ViewModel;
using TypeOEngine.Typedeaf.Core.Entities.Drawables;

namespace TypeDCore.ViewModel.Panels;

/// <summary>A property available for animation on a child.</summary>
public sealed class TimelinePropertyOption : ViewModelBase
{
    private bool _selected;
    internal event Action Changed;
    /// <summary>Gets the property name.</summary>
    public string Name { get; }
    /// <summary>Gets or sets whether this property is included in the layer.</summary>
    public bool IsSelected
    {
        get => _selected;
        set { if (SetProperty(ref _selected, value)) Changed?.Invoke(); }
    }
    internal TimelinePropertyOption(string name, bool selected) { Name = name; _selected = selected; }
}

/// <summary>A child and its selected properties in a timeline layer.</summary>
public sealed class TimelineLayerTarget : ViewModelBase
{
    /// <summary>Gets the child component, or null when it is unavailable.</summary>
    public Component Component { get; }
    /// <summary>Gets the child identifier.</summary>
    public string Id { get; }
    /// <summary>Gets the child display name.</summary>
    public string Name => Component?.Name ?? $"Missing: {Id}";
    /// <summary>Gets the properties available for this child.</summary>
    public IReadOnlyList<TimelinePropertyOption> Properties { get; }
    /// <summary>Gets whether the selected properties differ from the default selection.</summary>
    public bool HasCustomPropertySelection => Properties.Any(property => !property.IsSelected);
    /// <summary>Gets the names of the selected properties for display in a tooltip.</summary>
    public string PropertyTooltip
    {
        get
        {
            var names = Properties.Where(property => property.IsSelected).Select(property => property.Name).ToList();
            return names.Count == 0 ? "No properties selected" : "Keyframed properties:" + Environment.NewLine + string.Join(Environment.NewLine, names);
        }
    }

    internal TimelineLayerTarget(string id, Component component, IEnumerable<string> selected, Action changed)
    {
        Id = id;
        Component = component;
        var names = selected.ToHashSet(StringComparer.Ordinal);
        Properties = (component?.Properties.Where(TimelinePanelViewModel.CanAnimateProperty).Select(property => property.Name)
                ?? Enumerable.Empty<string>()).Concat(names).Distinct(StringComparer.Ordinal)
            .Select(name => new TimelinePropertyOption(name, names.Contains(name))).ToList();
        foreach (var option in Properties)
            option.Changed += () =>
            {
                OnPropertyChanged(nameof(HasCustomPropertySelection));
                OnPropertyChanged(nameof(PropertyTooltip));
                changed();
            };
    }
}

/// <summary>A timeline layer containing children, selected properties, and frame markers.</summary>
public sealed class TimelineLayer : ViewModelBase
{
    private string _name;
    private bool _disabled;
    private bool _blend;
    private double _weight = 50;
    internal SortedSet<int> Frames { get; } = new();
    internal Dictionary<int, AnimationKeyframe> Poses { get; } = new();
    internal List<AnimationEvent> EventMarkers { get; } = new();
    /// <summary>Gets the named event markers in this layer.</summary>
    public IReadOnlyList<AnimationEvent> Events => EventMarkers;
    /// <summary>Gets the children included in this layer.</summary>
    public ObservableCollection<TimelineLayerTarget> Targets { get; } = new();
    /// <summary>Gets or sets whether this layer's animation contribution is disabled.</summary>
    public bool Disabled { get => _disabled; set => SetProperty(ref _disabled, value); }
    /// <summary>Gets or sets whether this layer blends overlapping properties.</summary>
    public bool Blend { get => _blend; set => SetProperty(ref _blend, value); }
    /// <summary>Gets or sets the blend percentage.</summary>
    public double BlendWeight
    {
        get => _weight;
        set
        {
            if (!double.IsFinite(value) || value < 0 || value > 100) throw new ArgumentOutOfRangeException(nameof(value));
            SetProperty(ref _weight, value);
        }
    }

    /// <summary>Gets or sets the display name.</summary>
    public string Name
    {
        get => _name;
        set => SetProperty(ref _name, value);
    }

    /// <summary>Gets the keyframe positions in ascending order.</summary>
    public IReadOnlyCollection<int> Keyframes => Frames;

    internal TimelineLayer(string name) => _name = name;
}

/// <summary>Manages standalone timeline UI or the layers and poses of an AnimationEntity.</summary>
public sealed class TimelinePanelViewModel : ViewModelBase
{
    private TimelineLayer _selectedLayer;
    private int? _selectedKeyframe;
    private AnimationEvent _selectedEvent;
    private int _currentFrame;
    private int _endFrame = 240;
    private int _framesPerSecond = 24;
    private double _pixelsPerFrame = 8;
    private bool _isPlaying;
    private bool _previewEventsEnabled = true;
    private bool _previewStarted;
    private bool _loop;
    private double _playbackPosition;
    private int _nextLayer = 1;
    private bool _loading;
    private Component _selectedTarget;
    private TimelineLayerTarget _selectedLayerTarget;
    private string _status = "Select an AnimationEntity or one of its children to edit saved animation.";

    /// <summary>Gets the layers in display order.</summary>
    public ObservableCollection<TimelineLayer> Layers { get; } = new();
    /// <summary>Notifies the timeline surface that its state changed.</summary>
    public event Action Changed;
    /// <summary>Notifies the editor binding that saved animation data was edited.</summary>
    public event Action Edited;
    /// <summary>Raised for events crossed during editor preview playback.</summary>
    public event Action<IReadOnlyList<string>> PreviewEvents;
    /// <summary>Captures a child's editable designer values.</summary>
    public Func<Component, IReadOnlySet<string>, Dictionary<string, JsonElement>> CapturePose { get; set; }
    /// <summary>Gets whether the timeline is editing a saved animation.</summary>
    public bool IsAnimationBound { get; private set; }
    /// <summary>Gets the available animatable children.</summary>
    public IReadOnlyList<Component> AvailableTargets { get; private set; } = Array.Empty<Component>();
    /// <summary>Gets or sets the child to add to a layer.</summary>
    public Component SelectedTarget
    {
        get => _selectedTarget;
        set
        {
            if (SetProperty(ref _selectedTarget, value)) OnPropertyChanged(nameof(CanAddTarget));
        }
    }
    /// <summary>Gets whether a new layer can be created.</summary>
    public bool CanAddLayer => true;
    /// <summary>Gets whether the selected child can be added to the selected layer.</summary>
    public bool CanAddTarget => IsAnimationBound && SelectedLayer != null && SelectedTarget != null
        && !SelectedLayer.Targets.Any(target => target.Id == SelectedTarget.ID);
    /// <summary>Gets or sets the selected child in the layer.</summary>
    public TimelineLayerTarget SelectedLayerTarget
    {
        get => _selectedLayerTarget;
        set
        {
            if (SetProperty(ref _selectedLayerTarget, value))
            {
                OnPropertyChanged(nameof(HasSelectedTarget));
                OnPropertyChanged(nameof(SelectedTargetProperties));
            }
        }
    }
    /// <summary>Gets whether a layer child is selected.</summary>
    public bool HasSelectedTarget => SelectedLayerTarget != null;
    /// <summary>Gets the selected child's property choices.</summary>
    public IReadOnlyList<TimelinePropertyOption> SelectedTargetProperties => SelectedLayerTarget?.Properties
        ?? Array.Empty<TimelinePropertyOption>();
    /// <summary>Gets or sets the current help or error message.</summary>
    public string Status { get => _status; set => SetProperty(ref _status, value); }
    /// <summary>Gets or sets whether the selected pose interpolates to the next.</summary>
    public bool Interpolate
    {
        get => SelectedLayer != null && SelectedKeyframe.HasValue
            && SelectedLayer.Poses.TryGetValue(SelectedKeyframe.Value, out var pose) && pose.Interpolate;
        set
        {
            if (SelectedLayer == null || !SelectedKeyframe.HasValue
                || !SelectedLayer.Poses.TryGetValue(SelectedKeyframe.Value, out var pose) || pose.Interpolate == value) return;
            pose.Interpolate = value;
            OnPropertyChanged();
            NotifyEdited();
            Changed?.Invoke();
        }
    }

    /// <summary>Gets or sets whether the selected keyframe is protected from moving or deletion.</summary>
    public bool KeyframeLocked
    {
        get => SelectedLayer != null && SelectedKeyframe.HasValue
            && SelectedLayer.Poses.TryGetValue(SelectedKeyframe.Value, out var pose) && pose.Locked;
        set
        {
            if (SelectedLayer == null || !SelectedKeyframe.HasValue
                || !SelectedLayer.Poses.TryGetValue(SelectedKeyframe.Value, out var pose) || pose.Locked == value) return;
            pose.Locked = value;
            NotifyState();
            NotifyEdited();
        }
    }

    /// <summary>Gets or sets the layer used for keyframe operations.</summary>
    public TimelineLayer SelectedLayer
    {
        get => _selectedLayer;
        set
        {
            if (value != null && !Layers.Contains(value))
                throw new ArgumentException("The selected layer must belong to this timeline.", nameof(value));
            if (!SetProperty(ref _selectedLayer, value)) return;
            SelectedKeyframe = null;
            SelectedEvent = null;
            SelectedLayerTarget = value?.Targets.FirstOrDefault();
            NotifyState();
        }
    }

    /// <summary>Enables the selected layer and disables the others as one saved edit.</summary>
    public void SetActiveLayer()
    {
        if (SelectedLayer == null || Layers.All(layer => layer.Disabled == !ReferenceEquals(layer, SelectedLayer)))
            return;
        var clip = ExportClip();
        clip.SetActiveLayer(Layers.IndexOf(SelectedLayer));
        _loading = true;
        try
        {
            for (var index = 0; index < Layers.Count; index++)
                Layers[index].Disabled = clip.Layers[index].Disabled;
        }
        finally { _loading = false; }
        NotifyState();
        NotifyEdited();
    }

    /// <summary>Gets the selected keyframe, if any.</summary>
    public int? SelectedKeyframe
    {
        get => _selectedKeyframe;
        private set => SetProperty(ref _selectedKeyframe, value);
    }

    /// <summary>Gets the selected event marker.</summary>
    public AnimationEvent SelectedEvent
    {
        get => _selectedEvent;
        private set => SetProperty(ref _selectedEvent, value);
    }

    /// <summary>Gets or sets the playhead position, clamped to the timeline.</summary>
    public int CurrentFrame
    {
        get => _currentFrame;
        set
        {
            _playbackPosition = Math.Clamp(value, 0, EndFrame);
            if (SetProperty(ref _currentFrame, (int)_playbackPosition))
            {
                OnPropertyChanged(nameof(TimeDisplay));
                Changed?.Invoke();
            }
        }
    }

    /// <summary>Gets the earliest end frame that preserves all existing markers.</summary>
    public int MinimumEndFrame => Math.Max(1, Layers.SelectMany(layer => layer.Keyframes.Concat(layer.Events.Select(marker => marker.Frame))).DefaultIfEmpty(0).Max());

    /// <summary>Gets or sets the inclusive last frame. Existing keyframes are never truncated.</summary>
    public int EndFrame
    {
        get => _endFrame;
        set
        {
            if (value < MinimumEndFrame || value > 36000)
                throw new ArgumentOutOfRangeException(nameof(value), "The end frame must preserve all keyframes and be at most 36000.");
            if (!SetProperty(ref _endFrame, value)) return;
            CurrentFrame = Math.Min(CurrentFrame, value);
            OnPropertyChanged(nameof(TimelineStatus));
            NotifyState();
            NotifyEdited();
        }
    }

    /// <summary>Gets or sets the playback rate.</summary>
    public int FramesPerSecond
    {
        get => _framesPerSecond;
        set
        {
            if (value < 1 || value > 240) throw new ArgumentOutOfRangeException(nameof(value));
            if (SetProperty(ref _framesPerSecond, value))
            {
                OnPropertyChanged(nameof(TimeDisplay));
                OnPropertyChanged(nameof(TimelineStatus));
                NotifyEdited();
            }
        }
    }

    /// <summary>Gets or sets the horizontal zoom.</summary>
    public double PixelsPerFrame
    {
        get => _pixelsPerFrame;
        set
        {
            if (!double.IsFinite(value) || value < 2 || value > 40)
                throw new ArgumentOutOfRangeException(nameof(value));
            if (SetProperty(ref _pixelsPerFrame, value)) Changed?.Invoke();
        }
    }

    /// <summary>Gets whether playback is running.</summary>
    public bool IsPlaying
    {
        get => _isPlaying;
        private set
        {
            if (SetProperty(ref _isPlaying, value)) OnPropertyChanged(nameof(PlayLabel));
        }
    }

    /// <summary>Gets or sets whether editor playback emits animation events.</summary>
    public bool PreviewEventsEnabled
    {
        get => _previewEventsEnabled;
        set => SetProperty(ref _previewEventsEnabled, value);
    }

    /// <summary>Gets or sets whether playback wraps after the last frame.</summary>
    public bool Loop
    {
        get => _loop;
        set { if (SetProperty(ref _loop, value)) NotifyEdited(); }
    }
    /// <summary>Gets the transport button label.</summary>
    public string PlayLabel => IsPlaying ? "Pause" : "Play";
    /// <summary>Gets the current time in seconds.</summary>
    public string TimeDisplay => $"{CurrentFrame / (double)FramesPerSecond:0.000} s";
    /// <summary>Gets the inclusive frame count and total duration.</summary>
    public string TimelineStatus => $"{EndFrame + 1} frames | {(EndFrame + 1) / (double)FramesPerSecond:0.000} s";
    /// <summary>Gets whether a layer can be removed or receive a marker.</summary>
    public bool HasSelectedLayer => SelectedLayer != null;
    /// <summary>Gets whether a marker is selected.</summary>
    public bool HasSelectedKeyframe => SelectedKeyframe.HasValue;
    /// <summary>Gets whether the selected marker can be removed.</summary>
    public bool CanRemoveKeyframe => HasSelectedKeyframe && !KeyframeLocked;
    /// <summary>Gets whether the selected layer can move upward.</summary>
    public bool CanMoveUp => SelectedLayer != null && Layers.IndexOf(SelectedLayer) > 0;
    /// <summary>Gets whether the selected layer can move downward.</summary>
    public bool CanMoveDown => SelectedLayer != null && Layers.IndexOf(SelectedLayer) < Layers.Count - 1;

    /// <summary>Adds and selects an empty layer.</summary>
    public void AddLayer()
    {
        if (!CanAddLayer) return;
        var layer = new TimelineLayer($"Layer {_nextLayer++}");
        layer.PropertyChanged += LayerChanged;
        Layers.Add(layer);
        SelectedLayer = layer;
        NotifyEdited();
    }

    /// <summary>Adds the selected child to the selected layer with its editable properties selected.</summary>
    public void AddTarget()
    {
        if (!CanAddTarget) return;
        var target = new TimelineLayerTarget(SelectedTarget.ID, SelectedTarget,
            SelectedTarget.Properties.Where(CanAnimateProperty).Select(property => property.Name), NotifyEdited);
        SelectedLayer.Targets.Add(target);
        SelectedLayerTarget = target;
        OnPropertyChanged(nameof(CanAddTarget));
        NotifyEdited();
    }

    /// <summary>Removes the selected child and its recorded values from the selected layer.</summary>
    public void RemoveTarget()
    {
        if (SelectedLayer == null || SelectedLayerTarget == null) return;
        var target = SelectedLayerTarget;
        SelectedLayer.Targets.Remove(target);
        foreach (var pose in SelectedLayer.Poses.Values)
            pose.TargetValues.Remove(target.Id);
        SelectedLayerTarget = SelectedLayer.Targets.FirstOrDefault();
        OnPropertyChanged(nameof(CanAddTarget));
        NotifyEdited();
    }

    /// <summary>Updates the properties of a layer child as one animation edit.</summary>
    public void SetTargetProperties(TimelineLayerTarget target, IReadOnlySet<string> selected)
    {
        if (SelectedLayer == null || !SelectedLayer.Targets.Contains(target))
            throw new InvalidOperationException("The selected layer child is no longer available.");
        if (target.Properties.All(option => option.IsSelected == selected.Contains(option.Name))) return;
        var loading = _loading;
        _loading = true;
        try
        {
            foreach (var option in target.Properties) option.IsSelected = selected.Contains(option.Name);
        }
        finally { _loading = loading; }
        NotifyEdited();
    }

    internal static bool CanAnimateProperty(Property property) => !property.ReadOnly && !property.Hidden && property.GenerateCode
        && property.Name is not ("ID" or "Name" or "Clip");

    /// <summary>Merges child values into unlocked poses as one edit, preserving other properties and pose settings.</summary>
    public void MergeTargetKeyframes(TimelineLayer layer, TimelineLayerTarget target,
        IReadOnlyDictionary<int, Dictionary<string, JsonElement>> frames, int endFrame)
    {
        ArgumentNullException.ThrowIfNull(frames);
        if (!IsAnimationBound || !ReferenceEquals(SelectedLayer, layer) || !Layers.Contains(layer)
            || !layer.Targets.Contains(target) || target.Component is not { Removed: false } component
            || !AvailableTargets.Contains(component))
            throw new InvalidOperationException("The animation layer or child changed while the dialog was open.");
        if (frames.Count == 0 || endFrame < 1 || endFrame > 36000
            || frames.Any(frame => frame.Key < 0 || frame.Key > endFrame || frame.Value == null || frame.Value.Count == 0))
            throw new ArgumentException("Generated frames must fit within timeline frames 0 to 36000.", nameof(frames));
        var names = frames.Values.SelectMany(values => values.Keys).Distinct(StringComparer.Ordinal).ToList();
        if (names.Any(name => !component.Properties.Any(property => property.Name == name && CanAnimateProperty(property)))
            || frames.Values.Any(values => values.Values.Any(value => value.ValueKind == JsonValueKind.Undefined)))
            throw new InvalidOperationException("The generated animation contains unavailable properties or invalid values.");
        var clip = ExportClip();
        var data = clip.Layers[Layers.IndexOf(layer)];
        var poses = data.Keyframes.ToDictionary(pose => pose.Frame);
        foreach (var frame in frames)
        {
            poses.TryGetValue(frame.Key, out var pose);
            if (pose?.Locked == true)
                throw new InvalidOperationException($"Keyframe {frame.Key} is locked. Unlock it before generating this sequence.");
            if (pose == null)
            {
                pose = new AnimationKeyframe { Frame = frame.Key };
                data.Keyframes.Add(pose);
            }
            if (!pose.TargetValues.TryGetValue(target.Id, out var values))
                pose.TargetValues.Add(target.Id, values = new Dictionary<string, JsonElement>(StringComparer.Ordinal));
            foreach (var value in frame.Value) values[value.Key] = value.Value.Clone();
        }
        var selected = data.Targets.Single(child => child.TargetId == target.Id).Properties;
        foreach (var name in names)
            if (!selected.Contains(name)) selected.Add(name);
        clip.EndFrame = Math.Max(clip.EndFrame, endFrame);
        clip.Validate();
        LoadClip(clip, AvailableTargets.ToDictionary(child => child.ID, StringComparer.Ordinal));
        NotifyEdited();
    }

    /// <summary>Removes the selected layer and its markers.</summary>
    public void RemoveLayer()
    {
        if (SelectedLayer == null) return;
        var index = Layers.IndexOf(SelectedLayer);
        SelectedLayer.PropertyChanged -= LayerChanged;
        Layers.RemoveAt(index);
        SelectedLayer = Layers.Count == 0 ? null : Layers[Math.Min(index, Layers.Count - 1)];
        NotifyEdited();
    }

    /// <summary>Moves the selected layer one position up or down.</summary>
    public void MoveLayer(int direction)
    {
        if (direction != -1 && direction != 1) throw new ArgumentOutOfRangeException(nameof(direction));
        if (SelectedLayer == null) return;
        var index = Layers.IndexOf(SelectedLayer);
        var destination = index + direction;
        if (destination < 0 || destination >= Layers.Count) return;
        MoveLayerTo(SelectedLayer, destination);
    }

    /// <summary>Moves a layer to an absolute position, retaining the current selection and poses.</summary>
    public void MoveLayerTo(TimelineLayer layer, int destination)
    {
        var index = Layers.IndexOf(layer);
        if (index < 0 || destination < 0 || destination >= Layers.Count)
            throw new ArgumentOutOfRangeException(nameof(destination), "The layer and destination must belong to this timeline.");
        if (index == destination) return;
        var selected = SelectedLayer;
        var keyframe = SelectedKeyframe;
        var marker = SelectedEvent;
        var target = SelectedLayerTarget;
        Layers.Move(index, destination);
        // The bound ListBox can clear selection while processing a collection move.
        SelectedLayer = selected;
        SelectedKeyframe = keyframe;
        SelectedEvent = marker;
        SelectedLayerTarget = target;
        NotifyState();
        NotifyEdited();
    }

    /// <summary>Applies layer blending settings as a single animation edit.</summary>
    public void SetLayerBlending(TimelineLayer layer, bool blend, double weight)
    {
        if (!Layers.Contains(layer))
            throw new InvalidOperationException("The selected layer is no longer available.");
        if (!double.IsFinite(weight) || weight < 0 || weight > 100)
            throw new ArgumentOutOfRangeException(nameof(weight));
        if (layer.Blend == blend && layer.BlendWeight == weight) return;
        var loading = _loading;
        _loading = true;
        try
        {
            layer.Blend = blend;
            layer.BlendWeight = weight;
        }
        finally { _loading = loading; }
        Changed?.Invoke();
        NotifyEdited();
    }

    /// <summary>Adds or selects a marker on the selected layer at the playhead.</summary>
    public void AddKeyframe()
    {
        if (SelectedLayer == null) return;
        var values = new Dictionary<string, Dictionary<string, JsonElement>>(StringComparer.Ordinal);
        foreach (var target in SelectedLayer.Targets)
        {
            if (target.Component == null) throw new InvalidOperationException($"Child '{target.Id}' is unavailable.");
            var selected = target.Properties.Where(option => option.IsSelected).Select(option => option.Name).ToHashSet(StringComparer.Ordinal);
            values.Add(target.Id, (CapturePose ?? throw new InvalidOperationException("No pose recorder is attached."))(target.Component, selected));
        }
        SelectedLayer.Frames.Add(CurrentFrame);
        var interpolate = SelectedLayer.Poses.TryGetValue(CurrentFrame, out var existing) && existing.Interpolate;
        SelectedLayer.Poses[CurrentFrame] = new AnimationKeyframe
        {
            Frame = CurrentFrame, Interpolate = interpolate, Locked = existing?.Locked == true, TargetValues = values
        };
        SelectedEvent = null;
        SelectedKeyframe = CurrentFrame;
        NotifyState();
        NotifyEdited();
    }

    /// <summary>Selects an existing marker and places the playhead on it.</summary>
    public void SelectKeyframe(TimelineLayer layer, int frame)
    {
        if (!Layers.Contains(layer) || !layer.Frames.Contains(frame))
            throw new ArgumentException("The keyframe must belong to this timeline.");
        SelectedLayer = layer;
        _previewStarted = false;
        SelectedEvent = null;
        SelectedKeyframe = frame;
        CurrentFrame = frame;
        NotifyState();
    }

    /// <summary>Selects a playhead position without selecting a keyframe.</summary>
    public void SelectFrame(int frame)
    {
        _previewStarted = false;
        SelectedKeyframe = null;
        SelectedEvent = null;
        CurrentFrame = frame;
        NotifyState();
    }

    /// <summary>Adds a named event marker to the selected layer at the playhead.</summary>
    public void AddEvent(string name)
    {
        if (!IsAnimationBound || SelectedLayer == null)
            throw new InvalidOperationException("Select an animation layer before adding an event.");
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("An event name is required.", nameof(name));
        if (SelectedLayer.Events.Any(marker => marker.Frame == CurrentFrame))
            throw new InvalidOperationException("This layer already has an event at this frame.");
        var marker = new AnimationEvent { Name = name, Frame = CurrentFrame };
        SelectedLayer.EventMarkers.Add(marker);
        SelectedKeyframe = null;
        SelectedEvent = marker;
        NotifyState();
        NotifyEdited();
    }

    /// <summary>Selects an event marker and moves the playhead to it.</summary>
    public void SelectEvent(TimelineLayer layer, AnimationEvent marker)
    {
        if (!Layers.Contains(layer) || !layer.EventMarkers.Contains(marker))
            throw new ArgumentException("The event marker must belong to this timeline.");
        SelectedLayer = layer;
        _previewStarted = false;
        SelectedKeyframe = null;
        SelectedEvent = marker;
        CurrentFrame = marker.Frame;
        NotifyState();
    }

    /// <summary>Moves the selected event marker without replacing another event.</summary>
    public void MoveEvent(int frame)
    {
        if (SelectedLayer == null || SelectedEvent == null) return;
        frame = Math.Clamp(frame, 0, EndFrame);
        if (frame == SelectedEvent.Frame || SelectedLayer.Events.Any(marker => marker.Frame == frame)) return;
        SelectedEvent.Frame = frame;
        CurrentFrame = frame;
        NotifyState();
        NotifyEdited();
    }

    /// <summary>Removes the selected event marker.</summary>
    public void RemoveEvent()
    {
        if (SelectedLayer == null || SelectedEvent == null) return;
        SelectedLayer.EventMarkers.Remove(SelectedEvent);
        SelectedEvent = null;
        NotifyState();
        NotifyEdited();
    }

    /// <summary>Moves a selected marker, clamping to the timeline and rejecting collisions.</summary>
    public void MoveKeyframe(int frame)
    {
        if (SelectedLayer == null || !SelectedKeyframe.HasValue || KeyframeLocked) return;
        frame = Math.Clamp(frame, 0, EndFrame);
        if (frame == SelectedKeyframe.Value || SelectedLayer.Frames.Contains(frame)) return;
        SelectedLayer.Frames.Remove(SelectedKeyframe.Value);
        SelectedLayer.Frames.Add(frame);
        var pose = SelectedLayer.Poses[SelectedKeyframe.Value];
        SelectedLayer.Poses.Remove(SelectedKeyframe.Value);
        pose.Frame = frame;
        SelectedLayer.Poses.Add(frame, pose);
        SelectedKeyframe = frame;
        CurrentFrame = frame;
        NotifyState();
        NotifyEdited();
    }

    /// <summary>Removes the selected marker.</summary>
    public void RemoveKeyframe()
    {
        if (SelectedLayer == null || !CanRemoveKeyframe) return;
        SelectedLayer.Frames.Remove(SelectedKeyframe.Value);
        SelectedLayer.Poses.Remove(SelectedKeyframe.Value);
        SelectedKeyframe = null;
        NotifyState();
        NotifyEdited();
    }

    /// <summary>Toggles playback, restarting from zero when already at the end.</summary>
    public void TogglePlayback()
    {
        if (!IsPlaying && CurrentFrame == EndFrame) CurrentFrame = 0;
        IsPlaying = !IsPlaying;
        if (IsPlaying && !_previewStarted)
        {
            _previewStarted = true;
            EmitPreview(EventClip().EventsAt(CurrentFrame));
        }
    }

    /// <summary>Pauses playback without resetting the playhead.</summary>
    public void Pause() => IsPlaying = false;

    /// <summary>Pauses and moves by the requested number of frames.</summary>
    public void Step(int frames)
    {
        Pause();
        _previewStarted = false;
        CurrentFrame = (int)Math.Clamp((long)CurrentFrame + frames, 0, EndFrame);
    }

    /// <summary>Advances playback using elapsed time rather than timer tick counts.</summary>
    public void Advance(double seconds)
    {
        if (!double.IsFinite(seconds) || seconds < 0) throw new ArgumentOutOfRangeException(nameof(seconds));
        if (!IsPlaying) return;
        var previous = _playbackPosition;
        var position = _playbackPosition + seconds * FramesPerSecond;
        if (!double.IsFinite(position)) throw new ArgumentOutOfRangeException(nameof(seconds));
        if (PreviewEventsEnabled && IsAnimationBound)
            EmitPreview(EventClip().EventsCrossed(previous, seconds * FramesPerSecond, Loop));
        if (Loop)
            position %= EndFrame + 1;
        else if (position >= EndFrame)
        {
            position = EndFrame;
            Pause();
            _previewStarted = false;
        }

        CurrentFrame = (int)position;
        _playbackPosition = position;
    }

    private AnimationClip EventClip() => new()
    {
        EndFrame = EndFrame,
        Layers = Layers.Select(layer => new AnimationLayer
        {
            Disabled = layer.Disabled, Events = layer.Events.ToList()
        }).ToList()
    };

    private void EmitPreview(IEnumerable<AnimationEvent> markers)
    {
        if (!PreviewEventsEnabled || !IsAnimationBound) return;
        foreach (var marker in markers)
        {
            CurrentFrame = marker.Frame;
            PreviewEvents?.Invoke(new[] { marker.Name });
        }
    }

    private void NotifyState()
    {
        OnPropertyChanged(nameof(MinimumEndFrame));
        OnPropertyChanged(nameof(HasSelectedLayer));
        OnPropertyChanged(nameof(HasSelectedKeyframe));
        OnPropertyChanged(nameof(KeyframeLocked));
        OnPropertyChanged(nameof(CanRemoveKeyframe));
        OnPropertyChanged(nameof(CanMoveUp));
        OnPropertyChanged(nameof(CanMoveDown));
        OnPropertyChanged(nameof(CanAddTarget));
        OnPropertyChanged(nameof(Interpolate));
        Changed?.Invoke();
    }

    /// <summary>Loads saved clip state without recording edits or changing project properties.</summary>
    public void LoadClip(AnimationClip clip, IReadOnlyDictionary<string, Component> targets)
    {
        var copy = clip.Copy();
        var selectedIndex = SelectedLayer == null ? -1 : Layers.IndexOf(SelectedLayer);
        var selectedTargetId = SelectedLayerTarget?.Id;
        var selectedFrame = SelectedKeyframe;
        var selectedEvent = SelectedEvent;
        _loading = true;
        try
        {
            Pause();
            foreach (var layer in Layers) layer.PropertyChanged -= LayerChanged;
            SelectedLayer = null;
            Layers.Clear();
            IsAnimationBound = true;
            AvailableTargets = targets.Values.ToList();
            _endFrame = copy.EndFrame;
            _framesPerSecond = copy.FramesPerSecond;
            _loop = copy.Loop;
            foreach (var data in copy.Layers)
            {
                var layer = new TimelineLayer(data.Name)
                {
                    Disabled = data.Disabled,
                    Blend = data.Blend,
                    BlendWeight = data.Weight * 100
                };
                foreach (var target in data.Targets)
                    layer.Targets.Add(new TimelineLayerTarget(target.TargetId,
                        targets.TryGetValue(target.TargetId, out var component) ? component : null,
                        target.Properties, NotifyEdited));
                foreach (var pose in data.Keyframes)
                {
                    layer.Frames.Add(pose.Frame);
                    layer.Poses.Add(pose.Frame, pose);
                }
                layer.EventMarkers.AddRange(data.Events);
                layer.PropertyChanged += LayerChanged;
                Layers.Add(layer);
            }
            SelectedLayer = selectedIndex >= 0 && selectedIndex < Layers.Count ? Layers[selectedIndex] : Layers.FirstOrDefault();
            SelectedLayerTarget = SelectedLayer?.Targets.FirstOrDefault(target => target.Id == selectedTargetId)
                ?? SelectedLayer?.Targets.FirstOrDefault();
            if (SelectedLayer != null && selectedFrame.HasValue && SelectedLayer.Frames.Contains(selectedFrame.Value))
                SelectedKeyframe = selectedFrame;
            SelectedEvent = SelectedLayer?.Events.FirstOrDefault(marker =>
                selectedEvent != null && marker.Frame == selectedEvent.Frame && marker.Name == selectedEvent.Name);
            SelectedTarget = AvailableTargets.FirstOrDefault(target => ReferenceEquals(target, SelectedTarget))
                ?? AvailableTargets.FirstOrDefault();
            CurrentFrame = CurrentFrame;
            OnPropertyChanged(nameof(EndFrame));
            OnPropertyChanged(nameof(FramesPerSecond));
            OnPropertyChanged(nameof(Loop));
            OnPropertyChanged(nameof(TimeDisplay));
            OnPropertyChanged(nameof(TimelineStatus));
            OnPropertyChanged(nameof(IsAnimationBound));
            OnPropertyChanged(nameof(AvailableTargets));
            OnPropertyChanged(nameof(CanAddLayer));
            OnPropertyChanged(nameof(CanAddTarget));
            NotifyState();
        }
        finally { _loading = false; }
    }

    /// <summary>Creates an independent clip containing the current layers and recorded poses.</summary>
    public AnimationClip ExportClip() => new AnimationClip
    {
        EndFrame = EndFrame, FramesPerSecond = FramesPerSecond, Loop = Loop,
        Layers = Layers.Select(layer => new AnimationLayer
        {
            Name = layer.Name,
            Disabled = layer.Disabled,
            Blend = layer.Blend, Weight = layer.BlendWeight / 100,
            Targets = layer.Targets.Select(target => new AnimationLayerTarget
            {
                TargetId = target.Id,
                Properties = target.Properties.Where(option => option.IsSelected).Select(option => option.Name).ToList()
            }).ToList(),
            Keyframes = layer.Poses.Values.OrderBy(pose => pose.Frame).ToList(),
            Events = layer.Events.OrderBy(marker => marker.Frame).ToList()
        }).ToList()
    }.Copy();

    /// <summary>Releases the selected animation and returns to an empty standalone timeline.</summary>
    public void Unbind()
    {
        _loading = true;
        try
        {
            Pause();
            foreach (var layer in Layers) layer.PropertyChanged -= LayerChanged;
            SelectedLayer = null;
            Layers.Clear();
            AvailableTargets = Array.Empty<Component>();
            SelectedTarget = null;
            IsAnimationBound = false;
            OnPropertyChanged(nameof(IsAnimationBound));
            OnPropertyChanged(nameof(AvailableTargets));
            NotifyState();
            OnPropertyChanged(nameof(CanAddLayer));
        }
        finally { _loading = false; }
    }

    private void LayerChanged(object sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (_loading) return;
        Changed?.Invoke();
        NotifyEdited();
    }

    private void NotifyEdited()
    {
        OnPropertyChanged(nameof(CanAddLayer));
        if (!_loading) Edited?.Invoke();
    }
}
