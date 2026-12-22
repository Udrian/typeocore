using System.Diagnostics;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Primitives.PopupPositioning;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Data.Converters;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using TypeDCore.ViewModel.Panels;
using TypeD.Models.Data;
using TypeD.Models.Interfaces;
using TypeD.Helpers;
using TypeDCore.Models.Data.Hooks;

namespace TypeDCore.View.Panels;

/// <summary>A dockable timeline for saved animation poses or standalone session markers.</summary>
public partial class TimelinePanel : UserControl, IDisposable
{
    private readonly TimelinePanelViewModel _viewModel = new();
    private readonly TimelineSurface _surface;
    private readonly DispatcherTimer _timer;
    private readonly Stopwatch _clock = new();
    private bool _disposed;
    private readonly TimelineAnimationBinding _binding;
    private readonly Project _project;
    private readonly IHookModel _hooks;
    private readonly List<StackPanel> _toolbars = new();
    private TimelineLayer _pressedLayer;
    private IPointer _layerPointer;
    private Point _layerPressPosition;
    private bool _draggingLayer;

    /// <summary>Creates an empty timeline panel.</summary>
    public TimelinePanel()
    {
        InitializeComponent();
        DataContext = _viewModel;
        LayerList.AddHandler(ContextRequestedEvent, LayerList_ContextRequested, RoutingStrategies.Tunnel);
        TimelineScroll.AddHandler(ContextRequestedEvent, Timeline_ContextRequested, RoutingStrategies.Tunnel);
        _surface = new TimelineSurface(_viewModel, Edit)
        {
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top
        };
        _surface.GotFocus += (_, _) => _binding?.FocusTimeline();
        TimelineScroll.AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (e.GetCurrentPoint(TimelineScroll).Properties.IsLeftButtonPressed) _surface.Focus();
        }, RoutingStrategies.Bubble, handledEventsToo: true);
        SurfaceHost.Children.Add(_surface);
        _viewModel.Changed += RefreshSurface;
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
        _timer.Tick += Tick;
        RefreshSurface();
    }

    /// <summary>Creates a Timeline that edits the focused AnimationEntity in a project.</summary>
    public TimelinePanel(Project project, IResourceModel resources) : this()
    {
        _project = project;
        _hooks = resources.Get<IHookModel>();
        _binding = new TimelineAnimationBinding(project, resources, _viewModel, CanUseTimelineShortcuts);
    }

    private bool CanUseTimelineShortcuts()
    {
        if (!IsEffectivelyVisible || !IsEffectivelyEnabled) return false;
        static bool HasEligibleFocus(Control control) =>
            TopLevel.GetTopLevel(control) is Window { IsActive: true } window
            && window.FocusManager?.GetFocusedElement() is not TextBox;
        return HasEligibleFocus(this) || _toolbars.Any(HasEligibleFocus);
    }

    /// <summary>Creates the transport controls for the Animation Control toolbar group.</summary>
    public StackPanel CreateToolbarControl()
    {
        var toolbar = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 2,
            VerticalAlignment = VerticalAlignment.Center, IsEnabled = !_disposed
        };
        AddToolbarButton(toolbar, "StartButton", "Start", "Pause and return to frame zero",
            "M3,5 H5 V19 H3 Z M13,5 V19 L6,12 Z M21,5 V19 L14,12 Z", () => _viewModel.Step(-_viewModel.CurrentFrame));
        AddToolbarButton(toolbar, "PreviousButton", "Previous", "Pause and go back one frame",
            "M5,5 H8 V19 H5 Z M18,6 V18 L9,12 Z", () => _viewModel.Step(-1));
        AddToolbarButton(toolbar, "NextButton", "Next", "Pause and go forward one frame",
            "M16,5 H19 V19 H16 Z M6,6 L15,12 L6,18 Z", () => _viewModel.Step(1));
        var loop = new CheckBox { Name = "LoopToggle", Content = "Loop", Margin = new Thickness(4, 0) };
        loop.Bind(CheckBox.IsCheckedProperty, new Binding(nameof(TimelinePanelViewModel.Loop))
        {
            Source = _viewModel, Mode = BindingMode.TwoWay
        });
        toolbar.Children.Add(loop);
        var previewEvents = new ToggleButton { Name = "PreviewEventsToggle", Content = "Preview events", Margin = new Thickness(4, 0) };
        previewEvents.Bind(ToggleButton.IsCheckedProperty, new Binding(nameof(TimelinePanelViewModel.PreviewEventsEnabled))
        {
            Source = _viewModel, Mode = BindingMode.TwoWay
        });
        ToolTip.SetTip(previewEvents, "Emit animation events during timeline playback");
        toolbar.Children.Add(previewEvents);
        var (play, playIcon) = AddToolbarButton(toolbar, "PlayPauseButton", "Play", "Play",
            "M8,5 L19,12 L8,19 Z", TogglePlayback);
        playIcon.Bind(PathIcon.DataProperty, new Binding(nameof(TimelinePanelViewModel.IsPlaying))
        {
            Source = _viewModel,
            Converter = new FuncValueConverter<bool, Geometry>(playing => Geometry.Parse(playing
                ? "M6,5 H10 V19 H6 Z M14,5 H18 V19 H14 Z"
                : "M8,5 L19,12 L8,19 Z"))
        });
        play.Bind(ToolTip.TipProperty, new Binding(nameof(TimelinePanelViewModel.PlayLabel)) { Source = _viewModel });
        play.Bind(AutomationProperties.NameProperty, new Binding(nameof(TimelinePanelViewModel.PlayLabel)) { Source = _viewModel });
        _toolbars.Add(toolbar);
        return toolbar;
    }

    /// <summary>Creates the settings and recording controls for the Animation Timeline toolbar group.</summary>
    public StackPanel CreateTimelineToolbarControl()
    {
        var toolbar = new StackPanel
        {
            DataContext = _viewModel, Orientation = Orientation.Horizontal, Spacing = 4,
            VerticalAlignment = VerticalAlignment.Center, IsEnabled = !_disposed
        };
        var interpolate = new CheckBox { Name = "InterpolateToggle", Content = "Interpolate" };
        ToolTip.SetTip(interpolate, "Interpolate supported properties toward the next keyframe (shown by a teal connector); other properties hold their pose");
        interpolate.Bind(CheckBox.IsCheckedProperty, new Binding(nameof(TimelinePanelViewModel.Interpolate)) { Mode = BindingMode.TwoWay });
        interpolate.Bind(IsEnabledProperty, new Binding(nameof(TimelinePanelViewModel.HasSelectedKeyframe)));
        toolbar.Children.Add(interpolate);
        var (add, _) = AddToolbarButton(toolbar, "AddKeyframeButton", "Add keyframe", "Add keyframe",
            "M9,3 L17,12 L9,21 L1,12 Z M19,2 H21 V5 H24 V7 H21 V10 H19 V7 H16 V5 H19 Z",
            () => Edit(_viewModel.AddKeyframe));
        add.Bind(IsEnabledProperty, new Binding(nameof(TimelinePanelViewModel.HasSelectedLayer)));
        var (addEvent, _) = AddToolbarButton(toolbar, "AddEventButton", "Add event", "Add event",
            "M3,4 H16 V17 H3 Z M18,2 H20 V5 H23 V7 H20 V10 H18 V7 H15 V5 H18 Z",
            () => AddEvent_Click(null, null));
        addEvent.Bind(IsEnabledProperty, new Binding(nameof(TimelinePanelViewModel.IsAnimationBound)));
        _toolbars.Add(toolbar);
        return toolbar;
    }

    private static (Button Button, PathIcon Icon) AddToolbarButton(
        StackPanel toolbar, string name, string label, string tip, string data, Action action)
    {
        var icon = new PathIcon { Data = Geometry.Parse(data), Width = 16, Height = 16 };
        var button = new Button { Name = name, Padding = new Thickness(5), Content = icon };
        AutomationProperties.SetName(button, label);
        ToolTip.SetTip(button, tip);
        button.Click += (_, _) => action();
        toolbar.Children.Add(button);
        return (button, icon);
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        ResetLayerDrag();
        _timer.Stop();
        _timer.Tick -= Tick;
        _clock.Stop();
        _viewModel.Pause();
        foreach (var toolbar in _toolbars) toolbar.IsEnabled = false;
        _toolbars.Clear();
        _viewModel.Changed -= RefreshSurface;
        _binding?.Dispose();
    }

    /// <inheritdoc/>
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        ResetLayerDrag();
        _viewModel.Pause();
        _timer.Stop();
        _clock.Stop();
        _binding?.SetPreviewEnabled(false);
    }

    /// <inheritdoc/>
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _binding?.SetPreviewEnabled(true);
    }

    private void RefreshSurface()
    {
        _surface.Width = _viewModel.EndFrame * _viewModel.PixelsPerFrame + TimelineSurface.Padding * 2;
        _surface.Height = TimelineSurface.RulerHeight + Math.Max(1, _viewModel.Layers.Count) * TimelineSurface.LayerHeight;
        _surface.InvalidateVisual();
    }

    private void Tick(object sender, EventArgs e)
    {
        var elapsed = _clock.Elapsed.TotalSeconds;
        _clock.Restart();
        _viewModel.Advance(elapsed);
        if (!_viewModel.IsPlaying)
        {
            _timer.Stop();
            _clock.Stop();
        }
        var x = TimelineSurface.Padding + _viewModel.CurrentFrame * _viewModel.PixelsPerFrame;
        var offset = TimelineScroll.Offset.X;
        var width = TimelineScroll.Viewport.Width;
        if (width > 0 && (x < offset || x > offset + width - 16))
            TimelineScroll.Offset = new Vector(Math.Max(0, x - width / 2), TimelineScroll.Offset.Y);
    }

    private void TogglePlayback()
    {
        if (_disposed) return;
        _viewModel.TogglePlayback();
        if (_viewModel.IsPlaying)
        {
            _clock.Restart();
            _timer.Start();
        }
        else
        {
            _timer.Stop();
            _clock.Stop();
        }
    }

    private void Edit(Action action)
    {
        if (_binding == null) action();
        else _binding.TryEdit(action);
    }
    private void AddLayer_Click(object sender, RoutedEventArgs e) => Edit(_viewModel.AddLayer);
    private async void AddTarget_Click(object sender, RoutedEventArgs e)
    {
        var layer = _viewModel.SelectedLayer;
        if (layer == null) return;
        if (TopLevel.GetTopLevel(this) is not Window owner)
        {
            Edit(() => throw new InvalidOperationException("The Timeline needs a window to select a child."));
            return;
        }
        var choices = _viewModel.AvailableTargets
            .Where(child => layer.Targets.All(target => target.Id != child.ID)).ToList();
        var list = new ListBox
        {
            Name = "AvailableChildren", ItemsSource = choices,
            ItemTemplate = new FuncDataTemplate<Component>((child, _) => new TextBlock { Text = child.Name }),
            SelectedIndex = choices.Count > 0 ? 0 : -1
        };
        var message = new TextBlock { Text = "All available children are already in this layer.", IsVisible = choices.Count == 0 };
        var add = new Button { Content = "Add", Name = "ConfirmAddChild", IsEnabled = choices.Count > 0 };
        list.SelectionChanged += (_, _) => add.IsEnabled = list.SelectedItem != null;
        var dialog = CreateSelectionDialog("Add to layer", list, message, add);
        add.Click += (_, _) => dialog.Close(true);
        if (!await dialog.ShowDialog<bool>(owner)) return;
        Edit(() =>
        {
            if (!ReferenceEquals(layer, _viewModel.SelectedLayer) || list.SelectedItem is not Component child
                || !_viewModel.AvailableTargets.Contains(child) || layer.Targets.Any(target => target.Id == child.ID))
                throw new InvalidOperationException("The layer or child changed while the selection dialog was open.");
            _viewModel.SelectedTarget = child;
            _viewModel.AddTarget();
        });
    }

    private async void SelectProperties_Click(object sender, RoutedEventArgs e)
    {
        var layer = _viewModel.SelectedLayer;
        var target = _viewModel.SelectedLayerTarget;
        if (layer == null || target == null) return;
        if (TopLevel.GetTopLevel(this) is not Window owner)
        {
            Edit(() => throw new InvalidOperationException("The Timeline needs a window to select properties."));
            return;
        }
        var options = new StackPanel { Name = "PropertyChoices", Spacing = 4 };
        foreach (var property in target.Properties)
            options.Children.Add(new CheckBox { Content = property.Name, IsChecked = property.IsSelected });
        var message = new TextBlock { Text = "This child has no eligible properties.", IsVisible = target.Properties.Count == 0 };
        var apply = new Button { Content = "Apply", Name = "ApplyProperties" };
        var dialog = CreateSelectionDialog($"Select properties: {target.Name}",
            new ScrollViewer { Content = options, VerticalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto },
            message, apply);
        apply.Click += (_, _) => dialog.Close(true);
        if (!await dialog.ShowDialog<bool>(owner)) return;
        Edit(() =>
        {
            if (!ReferenceEquals(layer, _viewModel.SelectedLayer))
                throw new InvalidOperationException("The layer changed while the property dialog was open.");
            var selected = options.Children.OfType<CheckBox>().Where(check => check.IsChecked == true)
                .Select(check => (string)check.Content).ToHashSet(StringComparer.Ordinal);
            _viewModel.SetTargetProperties(target, selected);
        });
    }

    private static Window CreateSelectionDialog(string title, Control choices, Control message, Button confirm)
    {
        var cancel = new Button { Content = "Cancel", Name = "CancelSelection" };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right };
        buttons.Children.Add(cancel);
        buttons.Children.Add(confirm);
        var content = new Grid { Margin = new Thickness(12), RowDefinitions = new RowDefinitions("Auto,*,Auto"), RowSpacing = 8 };
        content.Children.Add(message);
        Grid.SetRow(choices, 1);
        content.Children.Add(choices);
        Grid.SetRow(buttons, 2);
        content.Children.Add(buttons);
        var dialog = new Window
        {
            Title = title, Width = 380, Height = 420, MinWidth = 280, MinHeight = 220,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, Content = content
        };
        cancel.Click += (_, _) => dialog.Close(false);
        return dialog;
    }

    private void RemoveTarget_Click(object sender, RoutedEventArgs e) => Edit(_viewModel.RemoveTarget);
    private void RemoveLayer_Click(object sender, RoutedEventArgs e) => Edit(_viewModel.RemoveLayer);
    private void SetActiveLayer_Click(object sender, RoutedEventArgs e) => Edit(_viewModel.SetActiveLayer);
    private void ToggleLayer_Click(object sender, RoutedEventArgs e) => Edit(() =>
    {
        if (_viewModel.SelectedLayer is { } layer) layer.Disabled = !layer.Disabled;
    });

    private async void LayerBlending_Click(object sender, RoutedEventArgs e)
    {
        var layer = _viewModel.SelectedLayer;
        if (layer == null) return;
        if (TopLevel.GetTopLevel(this) is not Window owner)
        {
            Edit(() => throw new InvalidOperationException("The Timeline needs a window to edit layer blending."));
            return;
        }
        var blend = new CheckBox { Name = "LayerBlend", Content = "Blend overlapping values", IsChecked = layer.Blend };
        var weight = new NumericUpDown
        {
            Name = "LayerBlendWeight", Minimum = 0, Maximum = 100, Increment = 5, Width = 120,
            Value = (decimal)layer.BlendWeight, IsEnabled = layer.Blend
        };
        blend.PropertyChanged += (_, change) =>
        {
            if (change.Property == CheckBox.IsCheckedProperty) weight.IsEnabled = blend.IsChecked == true;
        };
        var error = new TextBlock { Foreground = Avalonia.Media.Brushes.OrangeRed, TextWrapping = Avalonia.Media.TextWrapping.Wrap };
        var options = new StackPanel { Spacing = 8 };
        options.Children.Add(blend);
        options.Children.Add(new TextBlock { Text = "Weight %" });
        options.Children.Add(weight);
        options.Children.Add(error);
        var apply = new Button { Content = "Apply", Name = "ApplyLayerBlending" };
        var dialog = CreateSelectionDialog($"Animation blending: {layer.Name}", options,
            new TextBlock { Text = "Blend this layer with earlier enabled layers.", TextWrapping = Avalonia.Media.TextWrapping.Wrap }, apply);
        dialog.Height = 300;
        apply.Click += (_, _) =>
        {
            if (weight.Value is not (>= 0 and <= 100))
            {
                error.Text = "Enter a blend weight from 0 to 100.";
                return;
            }
            dialog.Close(true);
        };
        if (!await dialog.ShowDialog<bool>(owner)) return;
        Edit(() => _viewModel.SetLayerBlending(layer, blend.IsChecked == true, (double)weight.Value.Value));
    }

    private void AddKeyframe_Click(object sender, RoutedEventArgs e) => Edit(_viewModel.AddKeyframe);
    private void RemoveKeyframe_Click(object sender, RoutedEventArgs e) => Edit(_viewModel.RemoveKeyframe);

    private async void AddEvent_Click(object sender, RoutedEventArgs e)
    {
        var layer = _viewModel.SelectedLayer;
        var frame = _viewModel.CurrentFrame;
        if (layer == null || !_viewModel.IsAnimationBound || TopLevel.GetTopLevel(this) is not Window owner)
        {
            Edit(() => throw new InvalidOperationException("Select an animation layer before adding an event."));
            return;
        }
        var name = new TextBox { Name = "TimelineEventName", Watermark = "Event name" };
        var error = new TextBlock { Foreground = Brushes.OrangeRed, TextWrapping = TextWrapping.Wrap };
        var confirm = new Button { Name = "ConfirmTimelineEvent", Content = "Add", IsDefault = true };
        var cancel = new Button { Content = "Cancel", IsCancel = true };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8 };
        buttons.Children.Add(cancel);
        buttons.Children.Add(confirm);
        var content = new StackPanel { Margin = new Thickness(16), Spacing = 8 };
        content.Children.Add(new TextBlock { Text = $"Event name at frame {frame}" });
        content.Children.Add(name);
        content.Children.Add(error);
        content.Children.Add(buttons);
        var dialog = new Window
        {
            Title = "Add animation event", Width = 400, SizeToContent = SizeToContent.Height,
            CanResize = false, WindowStartupLocation = WindowStartupLocation.CenterOwner, Content = content
        };
        cancel.Click += (_, _) => dialog.Close(false);
        confirm.Click += (_, _) =>
        {
            var value = name.Text?.Trim();
            if (string.IsNullOrEmpty(value) || CSharpIdentifier.Sanitize(value) != value)
            {
                error.Text = "Enter a valid C# event name.";
                return;
            }
            if (!ReferenceEquals(_viewModel.SelectedLayer, layer) || _viewModel.CurrentFrame != frame ||
                layer.Events.Any(marker => marker.Frame == frame))
            {
                error.Text = "The selected layer or frame changed, or already contains an event.";
                return;
            }
            try
            {
                _binding?.ValidateEventName(value);
                _viewModel.AddEvent(value);
                if (!ReferenceEquals(_viewModel.SelectedLayer, layer) ||
                    !layer.Events.Any(marker => marker.Frame == frame && marker.Name == value))
                {
                    error.Text = _viewModel.Status;
                    return;
                }
                dialog.Close(true);
            }
            catch (Exception exception) when (exception is InvalidOperationException or ArgumentException)
            {
                error.Text = exception.Message;
            }
        };
        await dialog.ShowDialog<bool>(owner);
    }

    private void LayerName_GotFocus(object sender, RoutedEventArgs e)
    {
        if (sender is TextBox { DataContext: TimelineLayer layer }) _viewModel.SelectedLayer = layer;
    }

    private void Child_ContextRequested(object sender, ContextRequestedEventArgs e)
    {
        if (sender is not Border { DataContext: TimelineLayerTarget target, ContextMenu: { } menu } row) return;
        _viewModel.SelectedLayerTarget = target;
        var add = new MenuItem { Header = "Add to layer" };
        add.Click += AddTarget_Click;
        var remove = new MenuItem { Header = "Remove from layer" };
        remove.Click += RemoveTarget_Click;
        var properties = new MenuItem { Header = "Select Properties" };
        properties.Click += SelectProperties_Click;
        var items = new List<MenuItem> { add, remove, properties };
        if (_hooks != null && TopLevel.GetTopLevel(this) is Window owner)
        {
            var hook = _hooks.Shoot(new TimelineChildContextMenuHook
            {
                Project = _project, Owner = owner, Timeline = _viewModel,
                Layer = _viewModel.SelectedLayer, Target = target
            });
            items.AddRange(hook.Items);
        }
        menu.ItemsSource = items;
        menu.PlacementRect = e.TryGetPosition(row, out var position) ? new Rect(position, default(Size)) : null;
        menu.Open(row);
        e.Handled = true;
    }

    private void LayerList_ContextRequested(object sender, ContextRequestedEventArgs e)
    {
        if (e.Source is not Control source) return;
        var row = source.GetSelfAndVisualAncestors().OfType<Border>()
            .FirstOrDefault(border => border.DataContext is TimelineLayer && border.ContextMenu != null);
        if (row?.DataContext is not TimelineLayer layer) return;
        _viewModel.SelectedLayer = layer;
        row.ContextMenu.ItemsSource = CreateLayerMenuItems();
        row.ContextMenu.PlacementRect = e.TryGetPosition(row, out var position) ? new Rect(position, default(Size)) : null;
        row.ContextMenu.Open(row);
        e.Handled = true;
    }

    private MenuItem[] CreateLayerMenuItems()
    {
        var add = new MenuItem { Header = "Add layer" };
        add.Click += AddLayer_Click;
        var remove = new MenuItem { Header = "Remove layer", IsEnabled = _viewModel.HasSelectedLayer };
        remove.Click += RemoveLayer_Click;
        var toggle = new MenuItem
        {
            Header = _viewModel.SelectedLayer?.Disabled == true ? "Enable layer" : "Disable layer",
            IsEnabled = _viewModel.HasSelectedLayer
        };
        toggle.Click += ToggleLayer_Click;
        var blend = new MenuItem { Header = "Animation blending...", IsEnabled = _viewModel.HasSelectedLayer };
        blend.Click += LayerBlending_Click;
        var activate = new MenuItem { Header = "Set active layer", IsEnabled = _viewModel.HasSelectedLayer };
        activate.Click += SetActiveLayer_Click;
        return new[] { add, remove, activate, toggle, blend };
    }

    private void Timeline_ContextRequested(object sender, ContextRequestedEventArgs e)
    {
        if (!e.TryGetPosition(_surface, out var point))
        {
            var index = _viewModel.SelectedLayer == null ? 0 : _viewModel.Layers.IndexOf(_viewModel.SelectedLayer);
            point = new Point(TimelineSurface.Padding + _viewModel.CurrentFrame * _viewModel.PixelsPerFrame,
                TimelineSurface.RulerHeight + (index + 0.5) * TimelineSurface.LayerHeight);
        }
        _surface.Focus();
        _viewModel.Pause();
        var hit = _surface.HitTestTimeline(point);
        if (hit.Layer != null) _viewModel.SelectedLayer = hit.Layer;
        if (hit.Event != null) _viewModel.SelectEvent(hit.Layer, hit.Event);
        else if (hit.Keyframe.HasValue) _viewModel.SelectKeyframe(hit.Layer, hit.Keyframe.Value);
        else _viewModel.SelectFrame(hit.Frame);

        var items = new List<Control>();
        var add = new MenuItem { Header = "Add keyframe", IsEnabled = _viewModel.HasSelectedLayer };
        add.Click += AddKeyframe_Click;
        items.Add(add);
        var addEvent = new MenuItem { Header = "Add event...", IsEnabled = _viewModel.IsAnimationBound && _viewModel.HasSelectedLayer };
        addEvent.Click += AddEvent_Click;
        items.Add(addEvent);
        if (hit.Event != null)
        {
            var removeEvent = new MenuItem { Header = $"Remove event '{hit.Event.Name}'" };
            removeEvent.Click += (_, _) => Edit(_viewModel.RemoveEvent);
            items.Add(removeEvent);
        }
        if (hit.Keyframe.HasValue)
        {
            var remove = new MenuItem { Header = "Remove keyframe", IsEnabled = _viewModel.CanRemoveKeyframe };
            remove.Click += RemoveKeyframe_Click;
            items.Add(remove);
            var interpolate = new MenuItem
            {
                Header = "Interpolate", ToggleType = MenuItemToggleType.CheckBox, IsChecked = _viewModel.Interpolate
            };
            interpolate.Click += (_, _) => Edit(() => _viewModel.Interpolate = !_viewModel.Interpolate);
            items.Add(interpolate);
            var locked = new MenuItem { Header = _viewModel.KeyframeLocked ? "Unlock keyframe" : "Lock keyframe" };
            locked.Click += (_, _) => Edit(() => _viewModel.KeyframeLocked = !_viewModel.KeyframeLocked);
            items.Add(locked);
        }
        if (hit.Layer != null)
        {
            items.Add(new Separator());
            items.AddRange(CreateLayerMenuItems());
        }
        TimelineScroll.ContextMenu?.Close();
        var menu = new ContextMenu
        {
            ItemsSource = items, Placement = PlacementMode.AnchorAndGravity,
            PlacementAnchor = PopupAnchor.TopLeft, PlacementGravity = PopupGravity.BottomRight,
            PlacementRect = e.TryGetPosition(TimelineScroll, out var position) ? new Rect(position, default(Size)) : null
        };
        TimelineScroll.ContextMenu = menu;
        menu.Closed += (_, _) => _surface.Focus();
        menu.Open(TimelineScroll);
        e.Handled = true;
    }

    private void LayerDrag_PointerPressed(object sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed
            || sender is not Control { DataContext: TimelineLayer layer }) return;
        _viewModel.SelectedLayer = layer;
        _pressedLayer = layer;
        _layerPressPosition = e.GetPosition(this);
        _layerPointer = e.Pointer;
        e.Pointer.Capture(this);
        Focus();
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (!ReferenceEquals(_layerPointer, e.Pointer)) return;
        var delta = e.GetPosition(this) - _layerPressPosition;
        if (!_draggingLayer && Math.Abs(delta.X) + Math.Abs(delta.Y) >= 5) _draggingLayer = true;
        if (_draggingLayer)
        {
            var position = e.GetPosition(LayersScroll);
            if (position.X >= 0 && position.X < LayersScroll.Bounds.Width)
            {
                var scroll = position.Y < 24 ? -TimelineSurface.LayerHeight
                    : position.Y > LayersScroll.Bounds.Height - 24 ? TimelineSurface.LayerHeight : 0;
                LayersScroll.Offset = new Vector(0, Math.Max(0, LayersScroll.Offset.Y + scroll));
            }
            LayerDropIndicator.IsVisible = TryLayerInsertion(e, out var insertion);
            LayerDropIndicator.Margin = new Thickness(0, insertion * TimelineSurface.LayerHeight, 0, 0);
        }
        e.Handled = true;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (!ReferenceEquals(_layerPointer, e.Pointer)) return;
        var layer = _pressedLayer;
        var index = _viewModel.Layers.IndexOf(layer);
        var inside = TryLayerInsertion(e, out var insertion);
        var drop = _draggingLayer && index >= 0 && inside;
        ResetLayerDrag();
        if (drop) Edit(() => _viewModel.MoveLayerTo(layer, insertion > index ? insertion - 1 : insertion));
        e.Handled = true;
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        ResetLayerDrag();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key != Key.Escape || _pressedLayer == null) return;
        ResetLayerDrag();
        e.Handled = true;
    }

    private bool TryLayerInsertion(PointerEventArgs e, out int insertion)
    {
        insertion = Math.Clamp((int)Math.Floor(e.GetPosition(LayerList).Y / TimelineSurface.LayerHeight + 0.5),
            0, _viewModel.Layers.Count);
        var point = e.GetPosition(LayersScroll);
        return _viewModel.Layers.Contains(_pressedLayer) && new Rect(LayersScroll.Bounds.Size).Contains(point);
    }

    private void ResetLayerDrag()
    {
        var pointer = _layerPointer;
        _layerPointer = null;
        _pressedLayer = null;
        _draggingLayer = false;
        LayerDropIndicator.IsVisible = false;
        if (pointer?.Captured == this) pointer.Capture(null);
    }
}
