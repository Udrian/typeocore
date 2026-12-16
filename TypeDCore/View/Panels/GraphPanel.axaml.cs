using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives.PopupPositioning;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using TypeD.Helpers;
using TypeD.Models;
using TypeD.Models.Data;
using TypeD.Models.Data.Hooks;
using TypeD.Models.Interfaces;
using TypeD.Models.Providers.Interfaces;
using TypeD.View.Viewer;
using TypeD.ViewModel;
using TypeDCore.Code;
using TypeDCore.Models.Data.Hooks;
using TypeOEngine.Typedeaf.Core.Engine.Events;
using Path = Avalonia.Controls.Shapes.Path;

namespace TypeDCore.View.Panels;

/// <summary>Edits a component's event connections as a graph.</summary>
public partial class GraphPanel : UserControl, IDisposable
{
    private sealed record Node(string Key, string Label, Component Component);
    private sealed class ContextMenuModel(Project project) : ViewModelBase
    {
        public Project LoadedProject => project;
    }

    private readonly Project _project;
    private readonly IResourceModel _resources;
    private readonly IHookModel _hooks;
    private readonly INodeSelectionModel _selection;
    private readonly Dictionary<string, Border> _boxes = new();
    private readonly Dictionary<string, Border> _groupBoxes = new();
    private readonly Dictionary<string, string> _collapsedNodes = new();
    private readonly Dictionary<(string Key, string Event), Point> _outputs = new();
    private readonly Dictionary<(string Key, string Input), Point> _inputs = new();
    private readonly Dictionary<EventConnection, Point> _handlerInputs = new();
    private readonly List<Path> _lines = new();
    private readonly ViewerCamera _camera = new();
    private Component _root;
    private ContextMenu _componentMenu;
    private (string Source, string Event)? _pending;
    private string _dragKey;
    private string _resizeKey;
    private string _dragGroupId;
    private string _resizeGroupId;
    private Size _resizeStart;
    private Size _groupMinimumSize;
    private Size _resizeMaximumSize;
    private Point _dragStart;
    private Point _nodeStart;
    private bool _panning;
    private Point _panLastPosition;
    private bool _disposed;
    private const double NodeWidth = 250;
    private const double MinNodeWidth = 180;
    private const double ResizeGripSize = 16;
    private const double MinGroupWidth = 160;
    private const double MinGroupHeight = 90;
    private const double GroupHeaderHeight = 32;
    private const double LayoutEpsilon = 0.000001;
    private readonly IBrush OpenedNodeColor = new SolidColorBrush(Color.Parse("#245B86"));
    private readonly IBrush ChildNodeColor = new SolidColorBrush(Color.Parse("#35694A"));
    private readonly IBrush ExternalNodeColor = new SolidColorBrush(Color.Parse("#62437E"));
    private const string AllEventsIcon = "M3,5 H5 V7 H3 Z M8,5 H21 V7 H8 Z M3,11 H5 V13 H3 Z M8,11 H21 V13 H8 Z M3,17 H5 V19 H3 Z M8,17 H21 V19 H8 Z";
    private const string ConnectedEventsIcon = "M3,4 H21 L14,12 V19 L10,21 V12 Z";

    /// <summary>Creates a graph panel for a project.</summary>
    public GraphPanel(Project project, IResourceModel resources)
    {
        InitializeComponent();
        _project = project;
        _resources = resources;
        _hooks = resources.Get<IHookModel>();
        _selection = resources.Get<INodeSelectionModel>();
        DragDrop.SetAllowDrop(GraphViewport, true);
        DragDrop.AddDragOverHandler(GraphViewport, Graph_DragOver);
        DragDrop.AddDropHandler(GraphViewport, Graph_Drop);
        _camera.Changed += UpdateCamera;
        UpdateCamera();
        _hooks.AddHook<OpenComponentHook>(Opened);
        _hooks.AddHook<ComponentFocusHook>(Focused);
        _hooks.AddHook<CloseComponentHook>(Closed);
        _hooks.AddHook<ComponentAddedHook>(Added);
        _hooks.AddHook<ComponentRemovedHook>(Removed);
        _hooks.AddHook<ComponentMovedHook>(Moved);
        _hooks.AddHook<ComponentRemovedStateChangedHook>(RemovedStateChanged);
        _hooks.AddHook<ComponentTreeBuiltHook>(TreeBuilt);
        _hooks.AddHook<PropertyChangedHook>(NodePropertyChanged);
        _hooks.AddHook<ComponentIconChangedHook>(IconChanged);
        _hooks.AddHook<EventGraphChangedHook>(GraphChanged);
        if (ReferenceEquals(_selection.Project, project)) _root = _selection.OpenedComponent;
        Refresh();
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        _disposed = true;
        _componentMenu?.Close();
        _camera.Changed -= UpdateCamera;
        _hooks.RemoveHook<OpenComponentHook>(Opened);
        _hooks.RemoveHook<ComponentFocusHook>(Focused);
        _hooks.RemoveHook<CloseComponentHook>(Closed);
        _hooks.RemoveHook<ComponentAddedHook>(Added);
        _hooks.RemoveHook<ComponentRemovedHook>(Removed);
        _hooks.RemoveHook<ComponentMovedHook>(Moved);
        _hooks.RemoveHook<ComponentRemovedStateChangedHook>(RemovedStateChanged);
        _hooks.RemoveHook<ComponentTreeBuiltHook>(TreeBuilt);
        _hooks.RemoveHook<PropertyChangedHook>(NodePropertyChanged);
        _hooks.RemoveHook<ComponentIconChangedHook>(IconChanged);
        _hooks.RemoveHook<EventGraphChangedHook>(GraphChanged);
    }

    private void OnUI(Action action)
    {
        if (Dispatcher.UIThread.CheckAccess()) { if (!_disposed) action(); }
        else Dispatcher.UIThread.Post(() => { if (!_disposed) action(); });
    }

    private void Opened(OpenComponentHook hook)
    {
        if (ReferenceEquals(hook.Project, _project)) OnUI(() => { _root = hook.Component; Refresh(); });
    }

    private void Focused(ComponentFocusHook hook)
    {
        if (hook.Root && ReferenceEquals(hook.Project, _project) && hook.Component != null)
            OnUI(() => { _root = hook.Component; Refresh(); });
    }

    private void Closed(CloseComponentHook hook)
    {
        if (ReferenceEquals(hook.Project, _project) && ReferenceEquals(hook.Component, _root))
            OnUI(() => { _root = null; Refresh(); });
    }

    private void Added(ComponentAddedHook hook) => Changed(hook.Parent);
    private void Removed(ComponentRemovedHook hook) => Changed(hook.Parent);
    private void Moved(ComponentMovedHook hook) => Changed(hook.Parent);
    private void RemovedStateChanged(ComponentRemovedStateChangedHook hook) => Changed(hook.Parent);
    private void GraphChanged(EventGraphChangedHook hook) => Changed(hook.Component);
    private void NodePropertyChanged(PropertyChangedHook hook)
    {
        if (hook.Property?.Name == "Name") Changed(hook.Component);
    }
    private void TreeBuilt(ComponentTreeBuiltHook hook)
    {
        if (ReferenceEquals(hook.Tree, _project.ComponentTree)) OnUI(Refresh);
    }
    private void IconChanged(ComponentIconChangedHook hook)
    {
        if (ReferenceEquals(hook.Project, _project)) OnUI(Refresh);
    }

    private void Changed(Component component)
    {
        for (var current = component; current != null; current = current.ParentComponent)
            if (ReferenceEquals(current, _root))
            {
                OnUI(Refresh);
                return;
            }
    }

    private void Panel_GotFocus(object sender, RoutedEventArgs e)
    {
        if (_componentMenu != null) return;
        _selection.SetComponentBrowserActive(_project, null);
        _selection.SetNoTreeActive();
    }

    private void Refresh()
    {
        _componentMenu?.Close();
        _pending = null;
        _dragKey = null;
        _resizeKey = null;
        _dragGroupId = null;
        _resizeGroupId = null;
        GraphCanvas.Children.Clear();
        _boxes.Clear();
        _groupBoxes.Clear();
        _collapsedNodes.Clear();
        _outputs.Clear();
        _inputs.Clear();
        _handlerInputs.Clear();
        _lines.Clear();
        ValidationMessage.Text = "";
        var supported = _root?.Template?.Code is EventComponentCode;
        GraphCanvas.IsEnabled = supported;
        AddGroupButton.IsEnabled = supported && !_root.ReadOnly;
        if (!supported)
        {
            ValidationMessage.Text = _root == null ? "Open a component to edit events."
                : "Open a Scene, Entity, Drawable or EntityData component to edit events.";
            return;
        }
        if (_root.ReadOnly) ValidationMessage.Text = "This component is read only.";
        try { EventGraphModel.Validate(_root, _project); }
        catch (InvalidOperationException exception) { ValidationMessage.Text = exception.Message + " Remove or repair the connection to regenerate code."; }
        foreach (var group in _root.EventGraph.Groups.OrderBy(GroupDepth))
        {
            BuildGroup(group);
            if (CollapsedAncestor(group) is { } collapsed)
                foreach (var key in group.Nodes) _collapsedNodes[key] = collapsed.Id;
        }
        var nodes = EventGraphModel.Components(_root)
            .Select(pair => new Node(pair.Key, pair.Key.Length == 0 ? pair.Component.Name + " (self)"
                : pair.Component.Name + " : " + pair.Component.ClassName + " (" + pair.Key + ")", pair.Component)).ToList();
        nodes.Add(new Node(EventGraph.GlobalKey, "Global", null));
        // Keep broken endpoints visible so connections remain inspectable and removable after a tree edit.
        foreach (var key in _root.EventGraph.Connections.SelectMany(edge => new[] { edge.Source, edge.Target }).Distinct())
            if (nodes.All(node => node.Key != key)) nodes.Add(new Node(key, Display(key) + " (missing)", null));
        var ports = nodes.ToDictionary(node => node.Key, node => VisibleSignals(node.Key));
        var inputs = nodes.ToDictionary(node => node.Key, node => VisibleInputs(node.Key));
        var rowHeight = Math.Max(250, 120 + 28 * nodes.Max(node => Math.Max(ports[node.Key].Count,
            inputs[node.Key].Count + HandlerConnections(node.Key).Count)));
        for (var index = 0; index < nodes.Count; index++)
        {
            var node = nodes[index];
            var stored = _root.EventGraph.GetNode(node.Key);
            var x = stored?.X ?? 30 + index % 3 * 330;
            var y = stored?.Y ?? 30 + index / 3 * rowHeight;
            BuildNode(node, ports[node.Key], inputs[node.Key], new Point(x, y));
        }
        DrawEdges();
    }

    private List<EventSignalDefinition> VisibleSignals(string key)
    {
        try
        {
            var signals = EventGraphModel.Signals(_root, key, _project);
            return (_root.EventGraph.GetNode(key)?.ConnectedEventsOnly == true
                ? signals.Where(signal => _root.EventGraph.Connections.Any(edge => edge.Source == key &&
                    edge.Signal == signal.Name && edge.EventType == signal.EventType.FullName))
                : signals).ToList();
        }
        catch (InvalidOperationException exception)
        {
            ValidationMessage.Text = exception.Message;
            return new List<EventSignalDefinition>();
        }
    }

    private List<EventInputDefinition> VisibleInputs(string key)
    {
        try
        {
            var inputs = EventGraphModel.Inputs(_root, key, _project);
            return (_root.EventGraph.GetNode(key)?.ConnectedEventsOnly == true
                ? inputs.Where(input => _root.EventGraph.Connections.Any(edge => edge.Target == key && edge.Input == input.Name))
                : inputs).ToList();
        }
        catch (InvalidOperationException exception)
        {
            ValidationMessage.Text = exception.Message;
            return new List<EventInputDefinition>();
        }
    }

    private List<EventConnection> HandlerConnections(string key) => _root.EventGraph.Connections
        .Where(edge => edge.Target == key && edge.Input == null).ToList();

    private void AddGroup_Click(object sender, RoutedEventArgs e)
    {
        var x = _camera.X + GraphViewport.Bounds.Width / (2 * _camera.Zoom) - 200;
        var y = _camera.Y + GraphViewport.Bounds.Height / (2 * _camera.Zoom) - 150;
        Change("Add event group", graph => graph.Groups.Add(new EventGraphGroup { X = x, Y = y }));
    }

    private EventGraphGroup ParentGroup(EventGraphGroup group) =>
        _root.EventGraph.Groups.FirstOrDefault(candidate => candidate.Id == group.ParentGroupId);

    private int GroupDepth(EventGraphGroup group)
    {
        var depth = 0;
        var visited = new HashSet<string> { group.Id };
        for (var parent = ParentGroup(group); parent != null && visited.Add(parent.Id); parent = ParentGroup(parent))
            depth++;
        return depth;
    }

    private bool HasCollapsedParent(EventGraphGroup group)
    {
        var visited = new HashSet<string> { group.Id };
        for (var parent = ParentGroup(group); parent != null && visited.Add(parent.Id); parent = ParentGroup(parent))
            if (parent.Collapsed) return true;
        return false;
    }

    private bool IsNodeLayoutLocked(string key) =>
        _root.EventGraph.Groups.Any(group => group.ContentLocked && group.Nodes.Contains(key));

    private EventGraphGroup CollapsedAncestor(EventGraphGroup group)
    {
        EventGraphGroup collapsed = null;
        var visited = new HashSet<string>();
        for (var current = group; current != null && visited.Add(current.Id); current = ParentGroup(current))
            if (current.Collapsed) collapsed = current;
        return collapsed;
    }

    private bool IsDescendantOf(EventGraphGroup group, EventGraphGroup ancestor)
    {
        var visited = new HashSet<string> { group.Id };
        for (var parent = ParentGroup(group); parent != null && visited.Add(parent.Id); parent = ParentGroup(parent))
            if (parent.Id == ancestor.Id) return true;
        return false;
    }

    private EventGraphGroup FindContainingGroup(EventGraphGroup moving, Point position, Size size)
    {
        return _root.EventGraph.Groups
            .Where(group => group.Id != moving.Id && !IsDescendantOf(group, moving) &&
                !group.Collapsed && !HasCollapsedParent(group) &&
                _groupBoxes.TryGetValue(group.Id, out var groupBox) &&
                position.X >= Canvas.GetLeft(groupBox) - LayoutEpsilon &&
                position.Y >= Canvas.GetTop(groupBox) - LayoutEpsilon &&
                position.X + size.Width <= Canvas.GetLeft(groupBox) + groupBox.Width + LayoutEpsilon &&
                position.Y + size.Height <= Canvas.GetTop(groupBox) + groupBox.Height + LayoutEpsilon)
            .OrderBy(GroupDepth)
            .LastOrDefault();
    }

    private void BuildGroup(EventGraphGroup group)
    {
        var validColor = Color.TryParse(group.Color, out var color);
        if (!validColor)
        {
            ValidationMessage.Text = $"Invalid color '{group.Color}' for event group '{group.Name}'.";
            _resources.Get<ILogModel>().Log(ValidationMessage.Text);
            color = Color.Parse("#603A6480");
        }
        var title = new Border
        {
            Tag = "Move group",
            Background = Brushes.Transparent,
            Padding = new Thickness(6, 4),
            Child = new TextBlock { Text = group.Name, Foreground = Brushes.White, TextTrimming = TextTrimming.CharacterEllipsis }
        };
        var name = new TextBox { Text = group.Name, PlaceholderText = "Group name" };
        var picker = new ColorPicker { Color = color };
        var error = new TextBlock { Foreground = Brushes.Orange, TextWrapping = TextWrapping.Wrap };
        var save = new Button { Content = "Save" };
        var delete = new Button { Content = "Delete group" };
        var editor = new StackPanel { Spacing = 6, Width = 240 };
        editor.Children.Add(new TextBlock { Text = "Name" });
        editor.Children.Add(name);
        editor.Children.Add(new TextBlock { Text = "Background color" });
        editor.Children.Add(picker);
        editor.Children.Add(error);
        editor.Children.Add(save);
        editor.Children.Add(delete);
        var settings = new Button
        {
            Tag = "Group settings", Content = "...", IsEnabled = !_root.ReadOnly,
            Padding = new Thickness(4, 0), MinWidth = 0, MinHeight = 0,
            Flyout = new Flyout { Content = editor }
        };
        ToolTip.SetTip(settings, "Edit group");
        save.Click += (_, _) =>
        {
            var value = name.Text?.Trim();
            if (string.IsNullOrEmpty(value))
            {
                error.Text = "Enter a group name.";
                return;
            }
            var selectedColor = validColor && picker.Color == color ? group.Color : picker.Color.ToString();
            if (group.Name == value && group.Color == selectedColor) { settings.Flyout.Hide(); return; }
            settings.Flyout.Hide();
            Change("Edit event group", graph =>
            {
                var updated = graph.Groups.Single(item => item.Id == group.Id);
                updated.Name = value;
                updated.Color = selectedColor;
            });
        };
        delete.Click += (_, _) =>
        {
            settings.Flyout.Hide();
            Change("Delete event group", graph =>
            {
                var deleted = graph.Groups.Single(item => item.Id == group.Id);
                foreach (var child in graph.Groups.Where(item => item.ParentGroupId == group.Id))
                    child.ParentGroupId = deleted.ParentGroupId;
                graph.Groups.Remove(deleted);
            });
        };
        var collapse = new Button
        {
            Tag = "Toggle group", IsEnabled = !_root.ReadOnly,
            Content = new PathIcon
            {
                Data = Geometry.Parse(group.Collapsed ? "M6,4 L11,8 L6,12 Z" : "M4,6 L12,6 L8,11 Z"),
                Width = 16, Height = 16
            },
            Padding = new Thickness(4, 0), MinWidth = 0, MinHeight = 0
        };
        var collapseTip = group.Collapsed ? "Expand group" : "Collapse group";
        ToolTip.SetTip(collapse, collapseTip);
        Avalonia.Automation.AutomationProperties.SetName(collapse, collapseTip);
        collapse.Click += (_, _) => Change(collapseTip, graph =>
            graph.Groups.Single(item => item.Id == group.Id).Collapsed = !group.Collapsed);
        var lockTip = group.ContentLocked ? "Unlock group contents" : "Lock group contents";
        var lockButton = new Button
        {
            Tag = "Toggle group content lock", IsEnabled = !_root.ReadOnly,
            Content = new PathIcon
            {
                Data = Geometry.Parse(group.ContentLocked
                    ? "M3,7 H4 V5 A4,4 0 0 1 12,5 V7 H13 V15 H3 Z M6,7 H10 V5 A2,2 0 0 0 6,5 Z"
                    : "M3,7 H4 V5 A4,4 0 0 1 12,5 H10 A2,2 0 0 0 6,5 V7 H13 V15 H3 Z"),
                Width = 16, Height = 16
            },
            Padding = new Thickness(4, 0), MinWidth = 0, MinHeight = 0
        };
        ToolTip.SetTip(lockButton, lockTip);
        Avalonia.Automation.AutomationProperties.SetName(lockButton, lockTip);
        lockButton.Click += (_, _) => Change(lockTip, graph =>
            graph.Groups.Single(item => item.Id == group.Id).ContentLocked = !group.ContentLocked);
        var heading = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto,Auto"), Height = GroupHeaderHeight };
        heading.Children.Add(title);
        Grid.SetColumn(collapse, 1);
        heading.Children.Add(collapse);
        Grid.SetColumn(lockButton, 2);
        heading.Children.Add(lockButton);
        Grid.SetColumn(settings, 3);
        heading.Children.Add(settings);
        var layoutLocked = ParentGroup(group)?.ContentLocked == true;
        var grip = new Border
        {
            Tag = "Resize group", Width = ResizeGripSize, Height = ResizeGripSize,
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom,
            Background = Brushes.Transparent, IsEnabled = !_root.ReadOnly && !layoutLocked, IsVisible = !group.Collapsed,
            Cursor = new Cursor(StandardCursorType.BottomRightCorner),
            Child = new PathIcon
            {
                Data = Geometry.Parse("M2,14 L14,2 L14,5 L5,14 Z M8,14 L14,8 L14,11 L11,14 Z"),
                Width = 12, Height = 12, Foreground = Brushes.White, IsHitTestVisible = false
            }
        };
        var content = new Grid();
        content.Children.Add(heading);
        heading.VerticalAlignment = VerticalAlignment.Top;
        content.Children.Add(grip);
        var box = new Border
        {
            Tag = group, Width = Math.Max(MinGroupWidth, group.Width),
            Height = group.Collapsed ? GroupHeaderHeight + 2 : Math.Max(MinGroupHeight, group.Height),
            MinWidth = MinGroupWidth, MinHeight = group.Collapsed ? GroupHeaderHeight + 2 : MinGroupHeight, UseLayoutRounding = false,
            IsVisible = !HasCollapsedParent(group),
            ZIndex = _groupBoxes.Count,
            Background = new SolidColorBrush(color), BorderBrush = Brushes.SlateGray,
            BorderThickness = new Thickness(1), Child = content
        };
        title.PointerPressed += (_, e) =>
        {
            if (_root.ReadOnly || layoutLocked || _panning || !e.GetCurrentPoint(GraphCanvas).Properties.IsLeftButtonPressed) return;
            _dragGroupId = group.Id;
            _dragStart = e.GetPosition(GraphCanvas);
            _nodeStart = new Point(Canvas.GetLeft(box), Canvas.GetTop(box));
            e.Pointer.Capture(GraphViewport);
            e.Handled = true;
        };
        grip.PointerPressed += (_, e) =>
        {
            if (_root.ReadOnly || layoutLocked || _panning || !e.GetCurrentPoint(GraphCanvas).Properties.IsLeftButtonPressed) return;
            _resizeGroupId = group.Id;
            _dragStart = e.GetPosition(GraphCanvas);
            _resizeStart = new Size(box.Width, box.Height);
            _groupMinimumSize = GroupMinimumSize(group, box);
            _resizeMaximumSize = MaximumSizeWithinGroups(box, new[] { ParentGroup(group) });
            e.Pointer.Capture(GraphViewport);
            e.Handled = true;
        };
        Canvas.SetLeft(box, group.X);
        Canvas.SetTop(box, group.Y);
        GraphCanvas.Children.Add(box);
        _groupBoxes[group.Id] = box;
    }

    private Size GroupMinimumSize(EventGraphGroup group, Border groupBox)
    {
        var left = Canvas.GetLeft(groupBox);
        var top = Canvas.GetTop(groupBox);
        var width = MinGroupWidth;
        var height = MinGroupHeight;
        foreach (var childGroup in _root.EventGraph.Groups.Where(item => item.ParentGroupId == group.Id))
        {
            if (!_groupBoxes.TryGetValue(childGroup.Id, out var childBox)) continue;
            width = Math.Max(width, Canvas.GetLeft(childBox) + childBox.Width - left);
            height = Math.Max(height, Canvas.GetTop(childBox) + childBox.Height - top);
        }
        foreach (var key in group.Nodes)
        {
            if (!_boxes.TryGetValue(key, out var node)) continue;
            var x = Canvas.GetLeft(node);
            var y = Canvas.GetTop(node);
            width = Math.Max(width, x + node.Width - left);
            height = Math.Max(height, y + node.Height - top);
            if (x < left - LayoutEpsilon) width = Math.Max(width, groupBox.Width);
            if (y < top - LayoutEpsilon) height = Math.Max(height, groupBox.Height);
        }
        // Existing groups may already have protruding nodes; prevent further shrinking without jumping outward.
        return new Size(Math.Min(groupBox.Width, width), Math.Min(groupBox.Height, height));
    }

    private Size MaximumSizeWithinGroups(Border box, IEnumerable<EventGraphGroup> groups)
    {
        var width = double.PositiveInfinity;
        var height = double.PositiveInfinity;
        var x = Canvas.GetLeft(box);
        var y = Canvas.GetTop(box);
        var visited = new HashSet<string>();
        foreach (var group in groups)
        {
            for (var current = group; current != null && visited.Add(current.Id); current = ParentGroup(current))
            {
                if (!_groupBoxes.TryGetValue(current.Id, out var groupBox)) continue;
                var left = Canvas.GetLeft(groupBox);
                var top = Canvas.GetTop(groupBox);
                var maxWidth = x < left - LayoutEpsilon ? box.Width : left + groupBox.Width - x;
                var maxHeight = y < top - LayoutEpsilon ? box.Height : top + groupBox.Height - y;
                // Preserve existing oversized items without letting them grow further.
                width = Math.Min(width, Math.Max(box.Width, maxWidth));
                height = Math.Min(height, Math.Max(box.Height, maxHeight));
            }
        }
        return new Size(width, height);
    }

    private void BuildNode(Node node, List<EventSignalDefinition> events, List<EventInputDefinition> inputs, Point position)
    {
        var stored = _root.EventGraph.GetNode(node.Key);
        var layoutLocked = IsNodeLayoutLocked(node.Key);
        var handlers = HandlerConnections(node.Key);
        var width = Math.Max(MinNodeWidth, stored?.Width ?? NodeWidth);
        var minimumHeight = 66 + 28 * Math.Max(events.Count, inputs.Count + handlers.Count) + ResizeGripSize;
        var height = Math.Max(minimumHeight, stored?.Height ?? minimumHeight);
        var body = new StackPanel();
        var heading = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 4 };
        if (node.Component != null)
        {
            var icon = new Image
            {
                Source = IconCache.Get(_project, node.Component.ResolvedIcon),
                Width = 16, Height = 16, VerticalAlignment = VerticalAlignment.Center
            };
            icon.IsVisible = icon.Source != null;
            heading.Children.Add(icon);
        }
        var label = new TextBlock
        {
            Text = node.Label, TextTrimming = TextTrimming.CharacterEllipsis,
            Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center
        };
        Grid.SetColumn(label, 1);
        heading.Children.Add(label);
        var connectedOnly = _root.EventGraph.GetNode(node.Key)?.ConnectedEventsOnly == true;
        var toggle = new Button
        {
            IsEnabled = !_root.ReadOnly,
            Content = new PathIcon
            {
                Data = Geometry.Parse(connectedOnly ? ConnectedEventsIcon : AllEventsIcon),
                Width = 16, Height = 16
            },
            Padding = new Thickness(4, 0), Width = 26, Height = 24, MinWidth = 0, MinHeight = 0
        };
        var visibilityTip = connectedOnly
            ? "Showing connected events only. Click to show all available events."
            : "Showing all available events. Click to show connected events only.";
        ToolTip.SetTip(toggle, visibilityTip);
        Avalonia.Automation.AutomationProperties.SetName(toggle, visibilityTip);
        toggle.Click += (_, _) => Change("Change event port visibility", graph =>
            EnsureNode(graph, node.Key).ConnectedEventsOnly = !connectedOnly);
        Grid.SetColumn(toggle, 2);
        heading.Children.Add(toggle);
        var header = new Border
        {
            Background = node.Key == EventGraph.SelfKey ? OpenedNodeColor
                : EventGraph.IsConnectorKey(node.Key) ? ExternalNodeColor : ChildNodeColor,
            Padding = new Thickness(6, 4), Height = 36,
            Child = heading
        };
        ToolTip.SetTip(header, events.Count == 0 && EventGraph.IsConnectorKey(node.Key)
            ? node.Label + ": No exposed signals are available in this component's context." : node.Label);
        header.PointerPressed += (_, e) =>
        {
            if (_root.ReadOnly || layoutLocked || _panning || !e.GetCurrentPoint(GraphCanvas).Properties.IsLeftButtonPressed) return;
            _dragKey = node.Key;
            _dragStart = e.GetPosition(GraphCanvas);
            _nodeStart = new Point(Canvas.GetLeft(_boxes[node.Key]), Canvas.GetTop(_boxes[node.Key]));
            e.Pointer.Capture(GraphViewport);
            e.Handled = true;
        };
        if (node.Component != null)
            header.ContextMenu = CreateComponentContextMenu(header, node.Component);
        body.Children.Add(header);
        if (!EventGraph.IsConnectorKey(node.Key) && node.Component != null)
        {
            body.Children.Add(new TextBlock { Text = "> New Handle", Height = 28, Padding = new Thickness(6), Foreground = Brushes.LightGreen });
            _inputs[(node.Key, null)] = position + new Vector(0, 50);
        }
        else
            body.Children.Add(new TextBlock { Text = "External event source", Height = 28, Padding = new Thickness(6) });
        var rows = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions(node.Component == null ? "*" : "*,*")
        };
        var inputPorts = new StackPanel();
        var outputPorts = new StackPanel();
        rows.Children.Add(inputPorts);
        Grid.SetColumn(outputPorts, node.Component == null ? 0 : 1);
        rows.Children.Add(outputPorts);
        for (var index = 0; index < inputs.Count; index++)
        {
            var input = inputs[index];
            var port = new TextBlock
            {
                Tag = input, Text = "> " + input.Name + (input.EventType == null ? "" : " : " + ShortName(input.EventType.FullName)),
                Height = 28, Padding = new Thickness(6), Foreground = Brushes.LightGreen,
                Background = Brushes.Transparent, TextTrimming = TextTrimming.CharacterEllipsis
            };
            ToolTip.SetTip(port, input.Name + ": " + (input.EventType?.FullName ?? "Accepts any event payload"));
            _inputs[(node.Key, input.Name)] = position + new Vector(0, 78 + index * 28);
            var remove = new MenuItem
            {
                Header = "Disconnect input", IsEnabled = !_root.ReadOnly &&
                    _root.EventGraph.Connections.Any(edge => edge.Target == node.Key && edge.Input == input.Name)
            };
            remove.Click += (_, _) => Change("Disconnect input", graph =>
                graph.Connections.RemoveAll(edge => edge.Target == node.Key && edge.Input == input.Name));
            port.ContextMenu = CreateContextMenu(port, remove);
            inputPorts.Children.Add(port);
        }
        for (var index = 0; index < handlers.Count; index++)
        {
            var handler = handlers[index];
            var port = new TextBlock
            {
                Tag = handler, Text = "> " + handler.Handler, Height = 28, Padding = new Thickness(6),
                Foreground = Brushes.LightGreen, Background = Brushes.Transparent,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            ToolTip.SetTip(port, handler.Handler);
            _handlerInputs[handler] = position + new Vector(0, 78 + (inputs.Count + index) * 28);
            var remove = new MenuItem { Header = "Disconnect handler", IsEnabled = !_root.ReadOnly };
            remove.Click += (_, _) =>
            {
                var connectionIndex = _root.EventGraph.Connections.IndexOf(handler);
                if (connectionIndex < 0)
                {
                    _resources.Get<ILogModel>().Log("The event handler connection no longer exists.");
                    return;
                }
                Change("Disconnect handler", graph => graph.Connections.RemoveAt(connectionIndex));
            };
            port.ContextMenu = CreateContextMenu(port, remove);
            inputPorts.Children.Add(port);
        }
        for (var index = 0; index < events.Count; index++)
        {
            var signal = events[index];
            var eventName = EventGraphModel.SignalKey(signal);
            var port = new TextBlock
            {
                Tag = signal.Name,
                Text = signal.Name + " : " + ShortName(signal.EventType.FullName) + " >", Height = 28, Padding = new Thickness(6),
                HorizontalAlignment = HorizontalAlignment.Stretch, TextAlignment = TextAlignment.Right,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Background = Brushes.Transparent, Foreground = Brushes.LightSkyBlue
            };
            ToolTip.SetTip(port, signal.Name + ": " + signal.EventType.FullName + (signal.Global ? " (global)" : " (local)"));
            _outputs[(node.Key, eventName)] = position + new Vector(width, 78 + index * 28);
            port.PointerPressed += (_, e) =>
            {
                if (_root.ReadOnly || _panning || !e.GetCurrentPoint(GraphCanvas).Properties.IsLeftButtonPressed) return;
                _pending = (node.Key, eventName);
                e.Pointer.Capture(GraphViewport);
                e.Handled = true;
            };
            var remove = new MenuItem
            {
                Header = "Disconnect event",
                IsEnabled = !_root.ReadOnly && _root.EventGraph.Connections.Any(edge => edge.Source == node.Key &&
                    edge.Signal == signal.Name && edge.EventType == signal.EventType.FullName)
            };
            remove.Click += (_, _) => Change("Disconnect event", graph =>
            {
                graph.Connections.RemoveAll(edge => edge.Source == node.Key &&
                    edge.Signal == signal.Name && edge.EventType == signal.EventType.FullName);
            });
            port.ContextMenu = CreateContextMenu(port, remove);
            outputPorts.Children.Add(port);
        }
        body.Children.Add(rows);
        var content = new Grid { RowDefinitions = new RowDefinitions("*,Auto") };
        content.Children.Add(body);
        var grip = new Border
        {
            IsEnabled = !_root.ReadOnly && !layoutLocked,
            Tag = "Resize node", Width = ResizeGripSize, Height = ResizeGripSize,
            HorizontalAlignment = HorizontalAlignment.Right, Background = Brushes.Transparent,
            Cursor = new Cursor(StandardCursorType.BottomRightCorner),
            Child = new PathIcon
            {
                Data = Geometry.Parse("M2,14 L14,2 L14,5 L5,14 Z M8,14 L14,8 L14,11 L11,14 Z"),
                Width = 12, Height = 12, Foreground = Brushes.SlateGray, IsHitTestVisible = false
            }
        };
        ToolTip.SetTip(grip, "Drag to resize node");
        Grid.SetRow(grip, 1);
        content.Children.Add(grip);
        var box = new Border
        {
            Tag = node.Key, Width = width, Height = height, MinWidth = MinNodeWidth, MinHeight = minimumHeight,
            IsVisible = !_collapsedNodes.ContainsKey(node.Key),
            ZIndex = _groupBoxes.Count + 1,
            UseLayoutRounding = false, // Keep fractional world-space sizes aligned with connector endpoints.
            Background = new SolidColorBrush(Color.Parse("#252A32")),
            BorderBrush = Brushes.SlateGray, BorderThickness = new Thickness(1), Child = content
        };
        grip.PointerPressed += (_, e) =>
        {
            if (_root.ReadOnly || layoutLocked || _panning || !e.GetCurrentPoint(GraphCanvas).Properties.IsLeftButtonPressed) return;
            _resizeKey = node.Key;
            _dragStart = e.GetPosition(GraphCanvas);
            _resizeStart = new Size(box.Width, box.Height);
            _resizeMaximumSize = MaximumSizeWithinGroups(box, _root.EventGraph.Groups.Where(group => group.Nodes.Contains(node.Key)));
            e.Pointer.Capture(GraphViewport);
            e.Handled = true;
        };
        Canvas.SetLeft(box, position.X);
        Canvas.SetTop(box, position.Y);
        GraphCanvas.Children.Add(box);
        _boxes[node.Key] = box;
    }

    private ContextMenu CreateComponentContextMenu(Control header, Component component)
    {
        var menu = CreateContextMenu(header);
        menu.PlacementTarget = header;
        var preparing = false;
        var prepared = false;
        menu.Closed += (_, _) =>
        {
            if (ReferenceEquals(_componentMenu, menu)) _componentMenu = null;
        };
        menu.Opening += async (_, e) =>
        {
            if (prepared) return;
            e.Cancel = true;
            if (preparing) return;
            preparing = true;
            try
            {
                var root = _root;
                menu.Items.Clear();
                _selection.SetComponentExplorerActive();
                _hooks.Shoot(new ComponentFocusHook
                {
                    Project = _project, Component = component, Root = false,
                    Selection = _selection.SelectedNodes.Contains(component)
                        ? _selection.SelectedNodes : new[] { component }
                });
                try
                {
                    await _resources.Get<INodeClipboardModel>().RefreshAsync();
                }
                catch (Exception exception) when (exception is System.IO.IOException or System.Text.Json.JsonException
                    or InvalidOperationException or NotSupportedException)
                {
                    _resources.Get<ILogModel>().Log($"Could not read the node clipboard: {exception}");
                }
                if (_disposed || !ReferenceEquals(root, _root) || !ReferenceEquals(_selection.Project, _project)
                    || !ReferenceEquals(_selection.OpenedComponent, root) || !ReferenceEquals(_selection.SelectedNode, component)
                    || TopLevel.GetTopLevel(header) == null) return;
                _selection.SetComponentExplorerActive();
                var hook = new ComponentContextMenuHook
                {
                    Project = _project, OpenedComponent = root, SelectedComponent = component,
                    Menu = new TypeD.View.Menu()
                };
                _hooks.Shoot(hook);
                ViewHelper.InitContextMenu(menu, hook.Menu, new ContextMenuModel(_project));
                if (menu.Items.Count == 0) return;
                prepared = true;
                _componentMenu = menu;
                try { menu.Open(header); }
                finally
                {
                    prepared = false;
                    if (!menu.IsOpen && ReferenceEquals(_componentMenu, menu)) _componentMenu = null;
                }
            }
            finally { preparing = false; }
        };
        return menu;
    }

    private static ContextMenu CreateContextMenu(Control owner, params MenuItem[] items)
    {
        // Pointer placement can freeze a native popup at its initial, not fully measured size.
        var menu = new ContextMenu
        {
            ItemsSource = items.Length == 0 ? null : items,
            Placement = PlacementMode.AnchorAndGravity,
            PlacementAnchor = PopupAnchor.TopLeft,
            PlacementGravity = PopupGravity.BottomRight
        };
        owner.ContextRequested += (_, e) =>
        {
            if (e.Handled) return;
            var target = menu.PlacementTarget ?? e.Source as Control ?? owner;
            menu.PlacementRect = e.TryGetPosition(target, out var position)
                ? new Rect(position, default(Size)) : null;
        };
        return menu;
    }

    private void UpdateCamera()
    {
        GraphCanvas.RenderTransform = new MatrixTransform(new Matrix(
            _camera.Zoom, 0, 0, _camera.Zoom, -_camera.X * _camera.Zoom, -_camera.Y * _camera.Zoom));
        UpdateGrid();
    }

    private AddNodeCommandData DropRequest(DragEventArgs e)
    {
        if (_root == null || _root.ReadOnly || _root.Template?.Code is not EventComponentCode ||
            ViewerDragPayload.Component == null) return null;
        var point = e.GetPosition(GraphCanvas);
        var box = _boxes.Values.Reverse().FirstOrDefault(node => node.IsVisible &&
            new Rect(Canvas.GetLeft(node), Canvas.GetTop(node), node.Bounds.Width, node.Bounds.Height).Contains(point));
        var parent = box == null ? _root : EventGraphModel.FindComponent(_root, (string)box.Tag);
        return new AddNodeCommandData { Project = _project, Node = parent, Definition = ViewerDragPayload.Component };
    }

    private void Graph_DragOver(object sender, DragEventArgs e)
    {
        var request = DropRequest(e);
        e.DragEffects = request != null && _resources.Get<IEditorCommandRegistry>().Commands
            .FirstOrDefault(command => command.Id == "node.add-child")?.CanExecute(request) == true
            ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void Graph_Drop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        if (ViewerDragPayload.Component == null) return;
        var request = DropRequest(e);
        var added = request != null && _resources.Get<IEditorCommandRegistry>().Execute("node.add-child", request);
        e.DragEffects = added ? DragDropEffects.Copy : DragDropEffects.None;
        if (!added)
            _resources.Get<ILogModel>().Log("The dragged component cannot be added as a child at this graph location.");
    }

    private void Viewport_SizeChanged(object sender, SizeChangedEventArgs e) => UpdateGrid();

    private void UpdateGrid()
    {
        var spacing = 32 * _camera.Zoom;
        // Coarsen the world grid when zooming out to keep rendering bounded and readable.
        while (spacing < 16) spacing *= 2;
        MinorGrid.Data = GridGeometry(spacing);
        MajorGrid.Data = GridGeometry(spacing * 5);
    }

    private StreamGeometry GridGeometry(double spacing)
    {
        var size = GraphViewport.Bounds.Size;
        var geometry = new StreamGeometry();
        using var context = geometry.Open();
        var offsetX = (-_camera.X * _camera.Zoom % spacing + spacing) % spacing;
        var offsetY = (-_camera.Y * _camera.Zoom % spacing + spacing) % spacing;
        for (var x = offsetX; x <= size.Width; x += spacing)
        {
            context.BeginFigure(new Point(x, 0), false);
            context.LineTo(new Point(x, size.Height));
            context.EndFigure(false);
        }
        for (var y = offsetY; y <= size.Height; y += spacing)
        {
            context.BeginFigure(new Point(0, y), false);
            context.LineTo(new Point(size.Width, y));
            context.EndFigure(false);
        }
        return geometry;
    }

    private void Viewport_Pressed(object sender, PointerPressedEventArgs e)
    {
        if (e.GetCurrentPoint(GraphViewport).Properties.PointerUpdateKind != PointerUpdateKind.MiddleButtonPressed ||
            _dragKey != null || _resizeKey != null || _dragGroupId != null || _resizeGroupId != null || _pending != null) return;
        _panning = true;
        _panLastPosition = e.GetPosition(GraphViewport);
        e.Pointer.Capture(GraphViewport);
        e.Handled = true;
    }

    private void Viewport_WheelChanged(object sender, PointerWheelEventArgs e)
    {
        var position = e.GetPosition(GraphViewport);
        if (e.Delta.Y != 0)
            _camera.ZoomAt(position.X, position.Y, Math.Pow(1.15, e.Delta.Y));
        if (e.Delta.X != 0)
            _camera.Pan(e.Delta.X * 50, 0);
        e.Handled = true;
    }

    private void Viewport_CaptureLost(object sender, PointerCaptureLostEventArgs e)
    {
        _panning = false;
        if (_dragKey != null || _resizeKey != null || _dragGroupId != null || _resizeGroupId != null || _pending != null) Refresh();
    }

    private void Canvas_Moved(object sender, PointerEventArgs e)
    {
        if (_panning)
        {
            var position = e.GetPosition(GraphViewport);
            var delta = position - _panLastPosition;
            _camera.Pan(delta.X, delta.Y);
            _panLastPosition = position;
            e.Handled = true;
            return;
        }
        var point = e.GetPosition(GraphCanvas);
        if (_resizeGroupId != null && _groupBoxes.TryGetValue(_resizeGroupId, out var resizingGroup))
        {
            var delta = point - _dragStart;
            resizingGroup.Width = Math.Min(_resizeMaximumSize.Width, Math.Max(_groupMinimumSize.Width, _resizeStart.Width + delta.X));
            resizingGroup.Height = Math.Min(_resizeMaximumSize.Height, Math.Max(_groupMinimumSize.Height, _resizeStart.Height + delta.Y));
        }
        else if (_dragGroupId != null && _groupBoxes.TryGetValue(_dragGroupId, out var groupBox))
        {
            var position = _nodeStart + (point - _dragStart);
            var shift = position - new Point(Canvas.GetLeft(groupBox), Canvas.GetTop(groupBox));
            Canvas.SetLeft(groupBox, position.X);
            Canvas.SetTop(groupBox, position.Y);
            var group = _root.EventGraph.Groups.Single(item => item.Id == _dragGroupId);
            MoveGroupContents(group, shift);
            DrawEdges();
        }
        else if (_resizeKey != null && _boxes.TryGetValue(_resizeKey, out var resizingBox))
        {
            var delta = point - _dragStart;
            var width = Math.Min(_resizeMaximumSize.Width, Math.Max(resizingBox.MinWidth, _resizeStart.Width + delta.X));
            var shift = new Vector(width - resizingBox.Width, 0);
            resizingBox.Width = width;
            resizingBox.Height = Math.Min(_resizeMaximumSize.Height, Math.Max(resizingBox.MinHeight, _resizeStart.Height + delta.Y));
            foreach (var key in _outputs.Keys.Where(key => key.Key == _resizeKey).ToList()) _outputs[key] += shift;
            DrawEdges();
        }
        else if (_dragKey != null && _boxes.TryGetValue(_dragKey, out var box))
        {
            var delta = point - _dragStart;
            var x = _nodeStart.X + delta.X;
            var y = _nodeStart.Y + delta.Y;
            var shift = new Vector(x - Canvas.GetLeft(box), y - Canvas.GetTop(box));
            MoveNode(_dragKey, shift);
            DrawEdges();
        }
        else if (_pending != null) DrawEdges(point);
    }

    private void MoveNode(string key, Vector shift)
    {
        var box = _boxes[key];
        Canvas.SetLeft(box, Canvas.GetLeft(box) + shift.X);
        Canvas.SetTop(box, Canvas.GetTop(box) + shift.Y);
        foreach (var input in _inputs.Keys.Where(input => input.Key == key).ToList()) _inputs[input] += shift;
        foreach (var edge in _handlerInputs.Keys.Where(edge => edge.Target == key).ToList()) _handlerInputs[edge] += shift;
        foreach (var output in _outputs.Keys.Where(output => output.Key == key).ToList()) _outputs[output] += shift;
    }

    private void Canvas_Released(object sender, PointerReleasedEventArgs e)
    {
        if (_panning)
        {
            if (e.InitialPressMouseButton != MouseButton.Middle) return;
            _panning = false;
            e.Pointer.Capture(null);
            e.Handled = true;
            return;
        }
        if (e.InitialPressMouseButton != MouseButton.Left) return;
        var dragKey = _dragKey;
        var resizeKey = _resizeKey;
        var dragGroupId = _dragGroupId;
        var resizeGroupId = _resizeGroupId;
        var pendingConnection = _pending;
        _dragKey = null;
        _resizeKey = null;
        _dragGroupId = null;
        _resizeGroupId = null;
        _pending = null;
        e.Pointer.Capture(null);
        if (resizeGroupId != null)
        {
            var box = _groupBoxes[resizeGroupId];
            var size = new Size(box.Width, box.Height);
            if (size != _resizeStart)
                Change("Resize event group", graph =>
                {
                    var group = graph.Groups.Single(item => item.Id == resizeGroupId);
                    group.Width = size.Width;
                    group.Height = size.Height;
                });
        }
        else if (dragGroupId != null)
        {
            var box = _groupBoxes[dragGroupId];
            var position = new Point(Canvas.GetLeft(box), Canvas.GetTop(box));
            var shift = position - _nodeStart;
            var group = _root.EventGraph.Groups.Single(item => item.Id == dragGroupId);
            var parent = FindContainingGroup(group, position, new Size(box.Width, box.Height));
            if (shift != default(Vector) || group.ParentGroupId != parent?.Id)
                Change("Move event group", graph =>
                {
                    SaveGroupPositions(graph, dragGroupId, shift, new HashSet<string>());
                    graph.Groups.Single(item => item.Id == dragGroupId).ParentGroupId = parent?.Id;
                });
        }
        else if (resizeKey != null)
        {
            var box = _boxes[resizeKey];
            var size = new Size(box.Width, box.Height);
            if (size != _resizeStart)
                Change("Resize event node", graph =>
                {
                    var node = EnsureNode(graph, resizeKey);
                    node.Width = size.Width;
                    node.Height = size.Height;
                });
        }
        else if (dragKey != null)
        {
            var key = dragKey;
            var box = _boxes[key];
            var position = new Point(Canvas.GetLeft(box), Canvas.GetTop(box));
            if (position != _nodeStart)
            {
                var target = _root.EventGraph.Groups.Where(group => !group.Collapsed && !HasCollapsedParent(group) &&
                    _groupBoxes.TryGetValue(group.Id, out var groupBox) &&
                    position.X >= Canvas.GetLeft(groupBox) - LayoutEpsilon &&
                    position.Y >= Canvas.GetTop(groupBox) - LayoutEpsilon &&
                    position.X + box.Width <= Canvas.GetLeft(groupBox) + groupBox.Width + LayoutEpsilon &&
                    position.Y + box.Height <= Canvas.GetTop(groupBox) + groupBox.Height + LayoutEpsilon)
                    .OrderBy(GroupDepth).LastOrDefault();
                Change("Move event node", graph =>
                {
                    var node = EnsureNode(graph, key);
                    node.X = position.X;
                    node.Y = position.Y;
                    foreach (var group in graph.Groups) group.Nodes.RemoveAll(item => item == key);
                    if (target != null) graph.Groups.Single(group => group.Id == target.Id).Nodes.Add(key);
                });
            }
        }
        else if (pendingConnection is { } pending)
        {
            var point = e.GetPosition(GraphCanvas);
            var target = _inputs.Where(input => _boxes[input.Key.Key].IsVisible && Math.Abs(point.Y - input.Value.Y) < 16 &&
                    (input.Key.Input == null ? point.X >= input.Value.X - 16 && point.X <= input.Value.X + _boxes[input.Key.Key].Width
                        : point.X >= input.Value.X - 16 && point.X <= input.Value.X + _boxes[input.Key.Key].Width / 2))
                .OrderBy(input => Math.Abs(point.Y - input.Value.Y))
                .Select(input => input.Key).FirstOrDefault();
            if (target.Key != null) Connect(pending.Source, pending.Event, target.Key, target.Input);
            else DrawEdges();
        }
    }

    private void MoveGroupContents(EventGraphGroup group, Vector shift)
    {
        var visited = new HashSet<string> { group.Id };
        foreach (var key in group.Nodes.Distinct())
            if (_boxes.ContainsKey(key)) MoveNode(key, shift);
        foreach (var child in _root.EventGraph.Groups.Where(item => item.ParentGroupId == group.Id))
            MoveGroupVisuals(child, shift, visited);
    }

    private void MoveGroupVisuals(EventGraphGroup group, Vector shift, HashSet<string> visited)
    {
        if (!visited.Add(group.Id)) return;
        if (_groupBoxes.TryGetValue(group.Id, out var box))
        {
            Canvas.SetLeft(box, Canvas.GetLeft(box) + shift.X);
            Canvas.SetTop(box, Canvas.GetTop(box) + shift.Y);
        }
        foreach (var key in group.Nodes.Distinct())
            if (_boxes.ContainsKey(key)) MoveNode(key, shift);
        foreach (var child in _root.EventGraph.Groups.Where(item => item.ParentGroupId == group.Id))
            MoveGroupVisuals(child, shift, visited);
    }

    private void SaveGroupPositions(EventGraph graph, string groupId, Vector shift, HashSet<string> visited)
    {
        if (!visited.Add(groupId)) return;
        var group = graph.Groups.Single(item => item.Id == groupId);
        if (_groupBoxes.TryGetValue(groupId, out var groupBox))
        {
            group.X = Canvas.GetLeft(groupBox);
            group.Y = Canvas.GetTop(groupBox);
        }
        else
        {
            group.X += shift.X;
            group.Y += shift.Y;
        }
        foreach (var key in group.Nodes.Distinct())
        {
            if (_boxes.TryGetValue(key, out var nodeBox))
            {
                var node = EnsureNode(graph, key);
                node.X = Canvas.GetLeft(nodeBox);
                node.Y = Canvas.GetTop(nodeBox);
            }
            else if (graph.GetNode(key) is { X: not null, Y: not null } node)
            {
                node.X += shift.X;
                node.Y += shift.Y;
            }
        }
        foreach (var child in graph.Groups.Where(item => item.ParentGroupId == groupId))
            SaveGroupPositions(graph, child.Id, shift, visited);
    }

    private void DrawEdges(Point? preview = null)
    {
        foreach (var line in _lines) GraphCanvas.Children.Remove(line);
        _lines.Clear();
        if (_root == null) return;
        var edges = new List<(Point Start, Point End, string SourceGroup, string TargetGroup)>();
        foreach (var edge in _root.EventGraph.Connections)
        {
            if (_outputs.TryGetValue((edge.Source, edge.Signal + ":" + edge.EventType), out var start) &&
                (edge.Input == null ? _handlerInputs.TryGetValue(edge, out var end) : _inputs.TryGetValue((edge.Target, edge.Input), out end)))
            {
                _collapsedNodes.TryGetValue(edge.Source, out var sourceGroup);
                _collapsedNodes.TryGetValue(edge.Target, out var targetGroup);
                if (sourceGroup == null || sourceGroup != targetGroup)
                    edges.Add((start, end, sourceGroup, targetGroup));
            }
        }
        var outgoingCounts = edges.Where(edge => edge.SourceGroup != null).GroupBy(edge => edge.SourceGroup)
            .ToDictionary(group => group.Key, group => group.Count());
        var incomingCounts = edges.Where(edge => edge.TargetGroup != null).GroupBy(edge => edge.TargetGroup)
            .ToDictionary(group => group.Key, group => group.Count());
        var outgoingIndices = new Dictionary<string, int>();
        var incomingIndices = new Dictionary<string, int>();
        foreach (var edge in edges)
        {
            var start = edge.Start;
            var end = edge.End;
            if (edge.SourceGroup != null)
            {
                outgoingIndices.TryGetValue(edge.SourceGroup, out var index);
                start = GroupEndpoint(edge.SourceGroup, true, index, outgoingCounts[edge.SourceGroup]);
                outgoingIndices[edge.SourceGroup] = index + 1;
            }
            if (edge.TargetGroup != null)
            {
                incomingIndices.TryGetValue(edge.TargetGroup, out var index);
                end = GroupEndpoint(edge.TargetGroup, false, index, incomingCounts[edge.TargetGroup]);
                incomingIndices[edge.TargetGroup] = index + 1;
            }
            DrawLine(start, end);
        }
        if (preview.HasValue && _pending is { } pending && _outputs.TryGetValue((pending.Source, pending.Event), out var output))
            DrawLine(output, preview.Value);
    }

    private Point GroupEndpoint(string groupId, bool output, int index, int count)
    {
        var box = _groupBoxes[groupId];
        return new Point(Canvas.GetLeft(box) + (output ? box.Width : 0),
            Canvas.GetTop(box) + box.Height * (index + 1) / (count + 1));
    }

    private void DrawLine(Point start, Point end)
    {
        var curve = new StreamGeometry();
        using (var context = curve.Open())
        {
            context.BeginFigure(start, false);
            var offset = Math.Max(70, Math.Abs(end.X - start.X) / 2);
            context.CubicBezierTo(start + new Vector(offset, 0), end - new Vector(offset, 0), end);
            context.EndFigure(false);
        }
        var line = new Path
        {
            Data = curve, Stroke = Brushes.LightSkyBlue, StrokeThickness = 2,
            IsHitTestVisible = false, ZIndex = _groupBoxes.Count
        };
        _lines.Add(line);
        GraphCanvas.Children.Insert(_groupBoxes.Count, line);
    }

    private void Connect(string source, string signalKey, string target, string input = null)
    {
        var signal = EventGraphModel.Signals(_root, source, _project).Single(item => EventGraphModel.SignalKey(item) == signalKey);
        var eventType = signal.EventType.FullName;
        if (input != null)
        {
            try
            {
                EventGraphModel.ResolveInput(_root, new EventConnection { Target = target, Input = input }, signal.EventType, _project);
            }
            catch (InvalidOperationException exception)
            {
                ValidationMessage.Text = exception.Message;
                _resources.Get<ILogModel>().Log(exception.Message);
                return;
            }
        }
        Change("Connect event", graph =>
        {
            if (input != null && graph.Connections.Any(edge => edge.Source == source && edge.Signal == signal.Name &&
                edge.EventType == eventType && edge.Target == target && edge.Input == input)) return;
            if (input != null)
            {
                graph.Connections.Add(new EventConnection
                {
                    Source = source, Signal = signal.Name, EventType = eventType, Target = target, Input = input
                });
                return;
            }
            var name = CSharpIdentifier.Sanitize("On_" + Display(source) + "_" + signal.Name + "_" + Display(target));
            var handler = name;
            for (var index = 2; graph.Connections.Any(edge => edge.Handler == handler) || graph.Handlers.Any(item => item.Name == handler); index++) handler = name + index;
            graph.Connections.Add(new EventConnection { Source = source, Signal = signal.Name, EventType = eventType, Target = target, Handler = handler });
            graph.Handlers.Add(new EventGraphHandler
            {
                Name = handler, EventType = eventType,
                TargetType = target == EventGraph.SelfKey ? null : EventGraphModel.FindComponent(_root, target).FullName
            });
        });
    }

    private void Change(string title, Action<EventGraph> edit)
    {
        if (_root == null || _root.ReadOnly || _root.Template?.Code is not EventComponentCode)
        {
            _resources.Get<ILogModel>().Log("Open an editable TypeO component to change its event graph.");
            return;
        }
        var root = _root;
        var before = new EventGraph(root.EventGraph);
        var after = new EventGraph(before);
        edit(after);
        var resources = _resources;
        var project = _project;
        void Apply(EventGraph graph)
        {
            var restored = new EventGraph(graph);
            restored.Handlers.AddRange(root.EventGraph.Handlers
                .Where(handler => restored.Handlers.All(existing => existing.Name != handler.Name)));
            root.EventGraph = restored;
            resources.Get<IComponentProvider>().Save(project, root);
            try
            {
                EventGraphModel.Validate(root, project);
                resources.Get<IProjectModel>().SaveCode(root.Template.Code);
            }
            catch (InvalidOperationException exception)
            {
                resources.Get<ILogModel>().Log("Event graph saved, but code could not be generated: " + exception.Message);
            }
            resources.Get<IHookModel>().Shoot(new EventGraphChangedHook { Component = root });
        }
        Apply(after);
        resources.Get<ICommandHistoryModel>().Record(title, title + " in " + root.FullName, () => Apply(before), () => Apply(after));
    }

    private static EventGraphNode EnsureNode(EventGraph graph, string key)
    {
        var node = graph.GetNode(key);
        if (node != null) return node;
        node = new EventGraphNode { Key = key };
        graph.Nodes.Add(node);
        return node;
    }

    private static string Display(string key) => key == "" ? "Self" : key;
    private static string ShortName(string name) => name?.Split('.', '+').Last() ?? "?";
}
