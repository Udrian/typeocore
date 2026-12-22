using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Primitives.PopupPositioning;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using TypeD.Helpers;
using TypeD.Models;
using TypeD.Models.Data;
using TypeD.Models.Data.Hooks;
using TypeD.Models.Interfaces;
using TypeD.Models.Providers.Interfaces;
using TypeD.View.Viewer;
using TypeD.ViewModel;
using TypeDCore.Code;
using TypeDCore.Components;
using TypeDCore.Models.Data.Hooks;
using TypeOEngine.Typedeaf.Core.Engine.Events;
using Path = Avalonia.Controls.Shapes.Path;

namespace TypeDCore.View.Panels;

/// <summary>Edits a component's event connections as a graph.</summary>
public partial class GraphPanel : UserControl, IDisposable
{
    private sealed record Node(string Key, string Label, Component Component, EventRepeaterKind? Repeater = null, bool CustomCondition = false);
    private sealed record OutputPort(EventGraphSignal Signal, string Alias);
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
    private readonly Dictionary<EventConnection, Point> _payloadInputs = new();
    private Flyout _payloadFlyout;
    private readonly List<EventConnection> _inheritedConnections = new();
    private readonly List<Path> _lines = new();
    private readonly List<Border> _hiddenMarkers = new();
    private readonly List<StackPanel> _toolbars = new();
    private readonly ViewerCamera _camera = new();
    private Component _root;
    private ContextMenu _componentMenu;
    private (string Source, string Event)? _pending;
    private string _dragKey;
    private string _dragMarkerKey;
    private string _dragMarkerOwner;
    private Point _dragMarkerPosition;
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
    private readonly IBrush RepeaterNodeColor = new SolidColorBrush(Color.Parse("#78542C"));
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
        _hooks.AddHook<ComponentPublicStateChangedHook>(PublicStateChanged);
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
        UpdateToolbars();
        _toolbars.Clear();
        _componentMenu?.Close();
        _payloadFlyout?.Hide();
        _camera.Changed -= UpdateCamera;
        _hooks.RemoveHook<OpenComponentHook>(Opened);
        _hooks.RemoveHook<ComponentFocusHook>(Focused);
        _hooks.RemoveHook<CloseComponentHook>(Closed);
        _hooks.RemoveHook<ComponentAddedHook>(Added);
        _hooks.RemoveHook<ComponentRemovedHook>(Removed);
        _hooks.RemoveHook<ComponentMovedHook>(Moved);
        _hooks.RemoveHook<ComponentRemovedStateChangedHook>(RemovedStateChanged);
        _hooks.RemoveHook<ComponentPublicStateChangedHook>(PublicStateChanged);
        _hooks.RemoveHook<ComponentTreeBuiltHook>(TreeBuilt);
        _hooks.RemoveHook<PropertyChangedHook>(NodePropertyChanged);
        _hooks.RemoveHook<ComponentIconChangedHook>(IconChanged);
        _hooks.RemoveHook<EventGraphChangedHook>(GraphChanged);
    }

    /// <summary>Creates the controls for the Graph toolbar group.</summary>
    public StackPanel CreateToolbarControl()
    {
        var toolbar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2 };
        void Add(string name, string tip, string icon, Action action, double leftMargin = 0)
        {
            var button = new Button
            {
                Name = name,
                Padding = new Thickness(5),
                Margin = new Thickness(leftMargin, 0, 0, 0),
                Content = new PathIcon { Data = Geometry.Parse(icon), Width = 16, Height = 16 }
            };
            ToolTip.SetTip(button, tip);
            button.Click += (_, _) => action();
            toolbar.Children.Add(button);
        }

        Add("AddGroupButton", "Add group", "M3,3 H21 V8 H19 V5 H5 V19 H19 V16 H21 V21 H3 Z M14,11 H17 V8 H19 V11 H22 V13 H19 V16 H17 V13 H14 Z", AddGroup);
        Add("AddPassThroughButton", "Add pass-through repeater", "M3,10 H15 V6 L22,12 L15,18 V14 H3 Z", () => AddRepeater(EventRepeaterKind.PassThrough), 4);
        Add("AddAndRepeaterButton", "Add AND repeater", "M3,4 H11 C17,4 21,7 21,12 C21,17 17,20 11,20 H3 Z M6,7 V17 H11 C15,17 18,15 18,12 C18,9 15,7 11,7 Z", () => AddRepeater(EventRepeaterKind.And));
        Add("AddOrRepeaterButton", "Add OR repeater", "M3,4 C6,8 6,16 3,20 H10 C16,20 20,17 22,12 C20,7 16,4 10,4 Z M8,7 C9,10 9,14 8,17 H10 C14,17 17,15 19,12 C17,9 14,7 10,7 Z", () => AddRepeater(EventRepeaterKind.Or));
        Add("AddConditionRepeaterButton", "Add condition repeater", "M4,4 H20 V20 H4 Z M8,9 H16 V11 H8 Z M8,14 H13 V16 H8 Z", AddConditionRepeater, 4);
        _toolbars.Add(toolbar);
        UpdateToolbars();
        return toolbar;
    }

    private void UpdateToolbars()
    {
        var enabled = !_disposed && GraphCanvas.IsEnabled && _root?.Template?.Code is EventComponentCode && !_root.ReadOnly;
        foreach (var toolbar in _toolbars)
            toolbar.IsEnabled = enabled;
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

    private void Added(ComponentAddedHook hook)
    {
        for (var current = hook.Parent; current != null; current = current.ParentComponent)
            if (ReferenceEquals(current, _root))
            {
                OnUI(() =>
                {
                    if (ReferenceEquals(hook.Child.ParentComponent, hook.Parent))
                        ImportChildLayout(hook.Child);
                    Refresh();
                });
                return;
            }
    }
    private void Removed(ComponentRemovedHook hook) => Changed(hook.Parent);
    private void Moved(ComponentMovedHook hook) => Changed(hook.Parent);
    private void RemovedStateChanged(ComponentRemovedStateChangedHook hook) => Changed(hook.Parent);
    private void PublicStateChanged(ComponentPublicStateChangedHook hook) => Changed(hook.Parent);
    private void GraphChanged(EventGraphChangedHook hook) => OnUI(() =>
    {
        if (_root == null || hook.Component == null) return;
        var changed = false;
        foreach (var (_, component) in EventGraphModel.Components(_root))
            for (var declaring = component; declaring != null; declaring = declaring.BaseInheritedComponent)
            {
                if (declaring.FullName != hook.Component.FullName) continue;
                changed = true;
                if (ReferenceEquals(declaring, hook.Component)) continue;
                var contract = new EventGraph(hook.Component.EventGraph);
                declaring.EventGraph.Inputs = contract.Inputs;
                declaring.EventGraph.Emitters = contract.Emitters;
            }
        if (changed) Refresh();
    });
    private void NodePropertyChanged(PropertyChangedHook hook)
    {
        if (hook.Component?.Template is IServiceEventFilter) OnUI(Refresh);
        else if (hook.Property?.Name == "Name") Changed(hook.Component);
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
        _payloadFlyout?.Hide();
        _payloadFlyout = null;
        _pending = null;
        _dragKey = null;
        _dragMarkerKey = null;
        _dragMarkerOwner = null;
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
        _payloadInputs.Clear();
        _inheritedConnections.Clear();
        _lines.Clear();
        _hiddenMarkers.Clear();
        ValidationMessage.Text = "";
        var supported = _root?.Template?.Code is EventComponentCode;
        GraphCanvas.IsEnabled = supported;
        UpdateToolbars();
        if (!supported)
        {
            ValidationMessage.Text = _root == null ? "Open a component to edit events."
                : "Open a Scene, Entity, Logic, Drawable or EntityData component to edit events.";
            return;
        }
        if (_root.ReadOnly) ValidationMessage.Text = "This component is read only.";
        try { EventGraphModel.ValidateNodeKeys(_root); }
        catch (InvalidOperationException exception)
        {
            ValidationMessage.Text = exception.Message;
            GraphCanvas.IsEnabled = false;
            UpdateToolbars();
            return;
        }
        try { EventGraphModel.Validate(_root, _project); }
        catch (InvalidOperationException exception) { ValidationMessage.Text = exception.Message + " Remove or repair the connection to regenerate code."; }
        var components = EventGraphModel.Components(_root).ToList();
        _inheritedConnections.AddRange(InheritedConnections(_root, components));
        foreach (var group in _root.EventGraph.Groups.Where(IsGroupAvailable).OrderBy(GroupDepth))
        {
            BuildGroup(group);
            if (CollapsedAncestor(group) is { } collapsed)
                foreach (var key in group.Nodes) _collapsedNodes[key] = collapsed.Id;
        }
        var nodes = components.Where(pair => IsVisibleFromRoot(pair.Component))
            .Select(pair => new Node(pair.Key, pair.Key.Length == 0 ? pair.Component.Name + " (self)"
                : pair.Component.Name + " : " + pair.Component.ClassName + " (" + pair.Key + ")", pair.Component)).ToList();
        nodes.AddRange(_root.EventGraph.Nodes.Where(node => node.Repeater.HasValue)
            .Select(node => new Node(node.Key, RepeaterLabel(node.Repeater.Value), null, node.Repeater)));
        nodes.AddRange(_root.EventGraph.Nodes.Where(node => node.CustomConditionName != null)
            .Select(node => new Node(node.Key, "Condition repeater", null, CustomCondition: true)));
        nodes.Add(new Node(EventGraph.GlobalKey, "Global", null));
        // Keep broken endpoints visible so connections remain inspectable and removable after a tree edit.
        foreach (var key in _root.EventGraph.Connections.SelectMany(edge => new[] { edge.Source, edge.Target })
                     .Where(key => !IsHiddenEndpoint(key)).Distinct())
            if (nodes.All(node => node.Key != key)) nodes.Add(new Node(key, Display(key) + " (missing)", null));
        var ports = nodes.ToDictionary(node => node.Key, node => VisibleSignals(node.Key));
        var inputs = nodes.ToDictionary(node => node.Key, node => VisibleInputs(node.Key));
        var rowHeight = Math.Max(250, 120 + 28 * nodes.Max(node => Math.Max(ports[node.Key].Count,
            inputs[node.Key].Count + HandlerConnections(node.Key).Count + PayloadConnectionCount(node.Key, inputs[node.Key]))));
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

    private bool IsHiddenEndpoint(string key)
    {
        if (string.IsNullOrEmpty(key) || key == EventGraph.GlobalKey) return false;
        var component = _root;
        foreach (var id in key.Split('/'))
        {
            component = component.Children.FirstOrDefault(child => child.ID == id);
            if (component == null) return false;
            if (!IsVisibleFromRoot(component)) return true;
        }
        return false;
    }

    private bool IsVisibleFromRoot(Component component) => IsVisibleFrom(component, _root);

    private static bool IsVisibleFrom(Component component, Component root)
    {
        for (var node = component; node != null && node != root; node = node.ParentComponent)
            if (node.ParentComponent != root && node.IsInherited && !node.Public)
                return false;
        return true;
    }

    private List<EventConnection> InheritedConnections(Component root, List<(string Key, Component Component)> components)
    {
        var result = new List<EventConnection>();
        var visible = components.Where(pair => IsVisibleFrom(pair.Component, root)).Select(pair => pair.Key).ToHashSet();
        var available = components.Select(pair => pair.Key).ToHashSet();
        var definitions = new Dictionary<string, Component>();
        var provider = _resources.Get<IComponentProvider>();
        foreach (var pair in components.Where(pair => pair.Key.Length > 0 && visible.Contains(pair.Key)))
        {
            if (!definitions.TryGetValue(pair.Component.FullName, out var definition))
            {
                definition = provider.Load(_project, pair.Component.FullName) ?? pair.Component;
                definitions.Add(pair.Component.FullName, definition);
            }
            foreach (var connection in definition.EventGraph.Connections)
            {
                string Map(string key) => key == EventGraph.GlobalKey ? key : key == "" ? pair.Key : pair.Key + "/" + key;
                var source = Map(connection.Source);
                var target = Map(connection.Target);
                if ((source != EventGraph.GlobalKey && !available.Contains(source)) || !available.Contains(target))
                    continue;
                var copy = new EventConnection(connection) { Source = source, Target = target };
                if (copy.Signal == null)
                {
                    try { copy.Signal = EventGraphModel.ResolveSignal(pair.Component, connection, _project).Name; }
                    catch (InvalidOperationException exception)
                    {
                        ValidationMessage.Text = exception.Message;
                        _resources.Get<ILogModel>().Log(exception.Message);
                        continue;
                    }
                }
                copy.SourceAlias ??= definition.EventGraph.GetNode(connection.Source)?.SignalAliases?
                    .GetValueOrDefault(copy.Signal + ":" + connection.EventType) ?? "";
                result.Add(copy);
            }
        }
        return result;
    }

    private void ImportChildLayout(Component child)
    {
        if (_root == null || _root.ReadOnly || _root.Template?.Code is not EventComponentCode ||
            !IsVisibleFromRoot(child))
            return;

        var rootComponents = EventGraphModel.Components(_root).ToList();
        var childKey = rootComponents.FirstOrDefault(pair => ReferenceEquals(pair.Component, child)).Key;
        if (string.IsNullOrEmpty(childKey) ||
            _root.EventGraph.Groups.Any(group => group.ImportedComponentKey == childKey) ||
            _root.EventGraph.GetNode(childKey) != null)
            return;

        var sourceComponents = EventGraphModel.Components(child)
            .Where(pair => IsVisibleFrom(pair.Component, child)).ToList();
        var included = sourceComponents.Where(pair => IsVisibleFromRoot(pair.Component)).ToList();
        if (included.Count <= 1) return;

        var sourceGraph = child.EventGraph;
        var sourceConnections = sourceGraph.Connections.Concat(InheritedConnections(child, sourceComponents)).ToList();
        var keys = sourceComponents.Select(pair => pair.Key).Append(EventGraph.GlobalKey).ToList();
        var measurements = new Dictionary<string, (double Width, double Height)>();
        var maxRows = 0;
        foreach (var key in keys)
        {
            try
            {
                var signals = EventGraphModel.Signals(child, key, _project);
                var inputs = EventGraphModel.Inputs(child, key, _project);
                var storedNode = sourceGraph.GetNode(key);
                var connectedOnly = storedNode?.ConnectedEventsOnly == true;
                var signalCount = 0;
                foreach (var signal in signals)
                {
                    var signalKey = EventGraphModel.SignalKey(signal);
                    var edges = sourceConnections.Where(edge => edge.Source == key &&
                        edge.Signal == signal.Name && edge.EventType == signal.EventType.FullName).ToList();
                    var aliases = new List<string> { "" };
                    if (storedNode?.SignalAliasPorts?.TryGetValue(signalKey, out var selected) == true)
                        aliases.AddRange(selected);
                    if (storedNode?.SignalAliases?.TryGetValue(signalKey, out var legacy) == true)
                        aliases.Add(legacy);
                    aliases.AddRange(edges.Select(edge => ConnectionAlias(sourceGraph, edge)));
                    signalCount += aliases.Where(alias => alias != null).Distinct(StringComparer.Ordinal)
                        .Count(alias => !connectedOnly || edges.Any(edge => ConnectionAlias(sourceGraph, edge) == alias));
                }
                var inputCount = inputs.Count(input => !connectedOnly || sourceConnections.Any(edge =>
                    edge.Target == key && edge.Input == input.Name));
                var handlers = sourceConnections.Count(edge => edge.Target == key && edge.Input == null);
                var rows = Math.Max(signalCount, inputCount + handlers);
                maxRows = Math.Max(maxRows, rows);
                var stored = sourceGraph.GetNode(key);
                measurements[key] = (Math.Max(MinNodeWidth, stored?.Width ?? NodeWidth),
                    Math.Max(66 + 28 * rows + ResizeGripSize, stored?.Height ?? 0));
            }
            catch (InvalidOperationException exception)
            {
                ValidationMessage.Text = exception.Message;
                _resources.Get<ILogModel>().Log("Could not import the child graph layout: " + exception.Message);
                return;
            }
        }

        var rowHeight = Math.Max(250, 120 + 28 * maxRows);
        var positions = new Dictionary<string, Point>();
        foreach (var pair in included)
        {
            var index = keys.IndexOf(pair.Key);
            var stored = sourceGraph.GetNode(pair.Key);
            positions[pair.Key] = new Point(stored?.X ?? 30 + index % 3 * 330,
                stored?.Y ?? 30 + index / 3 * rowHeight);
        }

        var includedKeys = positions.Keys.ToHashSet();
        var groups = sourceGraph.Groups.Where(group => group.Nodes.Any(includedKeys.Contains)).ToList();
        for (var index = 0; index < groups.Count; index++)
        {
            var parent = sourceGraph.Groups.FirstOrDefault(group => group.Id == groups[index].ParentGroupId);
            if (parent != null && !groups.Contains(parent)) groups.Add(parent);
        }
        var minX = positions.Min(pair => pair.Value.X);
        var minY = positions.Min(pair => pair.Value.Y);
        var maxX = positions.Max(pair => pair.Value.X + measurements[pair.Key].Width);
        var maxY = positions.Max(pair => pair.Value.Y + measurements[pair.Key].Height);
        foreach (var group in groups)
        {
            minX = Math.Min(minX, group.X);
            minY = Math.Min(minY, group.Y);
            maxX = Math.Max(maxX, group.X + Math.Max(MinGroupWidth, group.Width));
            maxY = Math.Max(maxY, group.Y + Math.Max(MinGroupHeight, group.Height));
        }

        var right = _boxes.Values.Concat(_groupBoxes.Values)
            .Select(box => Canvas.GetLeft(box) + box.Width).DefaultIfEmpty(-30).Max();
        var groupX = right + 60;
        const double groupY = 30;
        var shift = new Vector(groupX + 20 - minX, groupY + GroupHeaderHeight + 20 - minY);
        string Map(string key) => key == "" ? childKey : childKey + "/" + key;
        var ids = groups.ToDictionary(group => group.Id, _ => Guid.NewGuid().ToString("N"));
        var wrapper = new EventGraphGroup
        {
            ImportedComponentKey = childKey, Name = child.Name, ContentLocked = true,
            X = groupX, Y = groupY, Width = Math.Max(MinGroupWidth, maxX - minX + 40),
            Height = Math.Max(MinGroupHeight, maxY - minY + GroupHeaderHeight + 40)
        };
        var grouped = groups.SelectMany(group => group.Nodes).ToHashSet();
        wrapper.Nodes.AddRange(includedKeys.Where(key => !grouped.Contains(key)).Select(Map));
        _root.EventGraph.Groups.Add(wrapper);
        foreach (var group in groups)
        {
            var copy = new EventGraphGroup(group)
            {
                Id = ids[group.Id],
                ParentGroupId = group.ParentGroupId != null && ids.TryGetValue(group.ParentGroupId, out var parentId)
                    ? parentId : wrapper.Id,
                ImportedComponentKey = group.ImportedComponentKey == null ? null : Map(group.ImportedComponentKey),
                X = group.X + shift.X, Y = group.Y + shift.Y,
                Nodes = group.Nodes.Where(includedKeys.Contains).Select(Map).ToList()
            };
            _root.EventGraph.Groups.Add(copy);
        }
        foreach (var pair in included)
        {
            var stored = sourceGraph.GetNode(pair.Key);
            var copy = stored == null ? new EventGraphNode() : new EventGraphNode(stored);
            copy.Key = Map(pair.Key);
            copy.X = positions[pair.Key].X + shift.X;
            copy.Y = positions[pair.Key].Y + shift.Y;
            _root.EventGraph.Nodes.Add(copy);
        }
        _resources.Get<IComponentProvider>().Save(_project, _root);
    }

    private static string PortKey(EventGraphSignal signal, string alias) =>
        EventGraphModel.SignalKey(signal) + (string.IsNullOrEmpty(alias) ? "" : "\u001f" + alias);

    private static string ConnectionAlias(EventGraph graph, EventConnection edge) =>
        edge.SourceAlias ?? graph.GetNode(edge.Source)?.SignalAliases?.GetValueOrDefault(edge.Signal + ":" + edge.EventType) ?? "";

    private List<OutputPort> VisibleSignals(string key)
    {
        try
        {
            var signals = EventGraphModel.Signals(_root, key, _project);
            var stored = _root.EventGraph.GetNode(key);
            var ports = new List<OutputPort>();
            foreach (var signal in signals)
            {
                var signalKey = EventGraphModel.SignalKey(signal);
                var aliases = new List<string> { "" };
                if (stored?.SignalAliasPorts?.TryGetValue(signalKey, out var selected) == true)
                    aliases.AddRange(selected);
                if (stored?.SignalAliases?.TryGetValue(signalKey, out var legacy) == true)
                    aliases.Add(legacy);
                aliases.AddRange(AllConnections().Where(edge => edge.Source == key &&
                    edge.Signal == signal.Name && edge.EventType == signal.EventType.FullName)
                    .Select(edge => ConnectionAlias(_root.EventGraph, edge)));
                foreach (var alias in aliases.Where(alias => alias != null).Distinct(StringComparer.Ordinal))
                    if (stored?.ConnectedEventsOnly != true || AllConnections().Any(edge => edge.Source == key &&
                        edge.Signal == signal.Name && edge.EventType == signal.EventType.FullName &&
                        ConnectionAlias(_root.EventGraph, edge) == alias))
                        ports.Add(new OutputPort(signal, alias));
            }
            return ports;
        }
        catch (InvalidOperationException exception)
        {
            ValidationMessage.Text = exception.Message;
            return new List<OutputPort>();
        }
    }

    private List<string> AvailableAliases(Component service)
    {
        var filter = (IServiceEventFilter)service.Template;
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var game in _resources.Get<IComponentProvider>().ListAll(_project)
                     .Where(component => component.IsBasedOn(typeof(TypeOEngine.Typedeaf.Core.Game))))
            for (var current = game; current != null; current = current.BaseInheritedComponent)
                foreach (var child in current.Children.Where(child => !child.Removed &&
                             child.RootBaseComponent.FullName == service.RootBaseComponent.FullName))
                    names.UnionWith(filter.GetAliases(child));
        return names.OrderBy(name => name, StringComparer.Ordinal).ToList();
    }

    private List<EventGraphInput> VisibleInputs(string key)
    {
        try
        {
            var inputs = EventGraphModel.Inputs(_root, key, _project).ToList();
            foreach (var edge in AllConnections().Where(edge => edge.Target == key && edge.Input?.StartsWith("$state:", StringComparison.Ordinal) == true))
                if (inputs.All(input => input.Name != edge.Input))
                    inputs.Add(EventGraphModel.ConnectionInput(_root, edge, _project));
            return (_root.EventGraph.GetNode(key)?.ConnectedEventsOnly == true
                ? inputs.Where(input => AllConnections().Any(edge => edge.Target == key && edge.Input == input.Name))
                : inputs).ToList();
        }
        catch (InvalidOperationException exception)
        {
            ValidationMessage.Text = exception.Message;
            return new List<EventGraphInput>();
        }
    }

    private IEnumerable<EventConnection> AllConnections() => _root.EventGraph.Connections.Concat(_inheritedConnections);

    private List<EventConnection> HandlerConnections(string key) => AllConnections()
        .Where(edge => edge.Target == key && edge.Input == null).ToList();

    private void AddGroup()
    {
        var x = _camera.X + GraphViewport.Bounds.Width / (2 * _camera.Zoom) - 200;
        var y = _camera.Y + GraphViewport.Bounds.Height / (2 * _camera.Zoom) - 150;
        Change("Add event group", graph => graph.Groups.Add(new EventGraphGroup { X = x, Y = y }));
    }

    private EventGraphGroup ParentGroup(EventGraphGroup group) =>
        _root.EventGraph.Groups.FirstOrDefault(candidate => candidate.Id == group.ParentGroupId);

    private bool IsGroupAvailable(EventGraphGroup group)
    {
        var visited = new HashSet<string>();
        for (var current = group; current != null && visited.Add(current.Id); current = ParentGroup(current))
        {
            if (current.ImportedComponentKey == null) continue;
            var component = EventGraphModel.FindComponent(_root, current.ImportedComponentKey);
            if ((component == null || !IsVisibleFromRoot(component)) && !GroupHasVisibleNodes(current)) return false;
        }
        return true;
    }

    private bool GroupHasVisibleNodes(EventGraphGroup group)
    {
        var pending = new Stack<EventGraphGroup>();
        var visited = new HashSet<string>();
        pending.Push(group);
        while (pending.TryPop(out var current))
        {
            if (!visited.Add(current.Id)) continue;
            foreach (var key in current.Nodes)
            {
                if (key == EventGraph.GlobalKey) return true;
                var component = EventGraphModel.FindComponent(_root, key);
                if (component != null && IsVisibleFromRoot(component)) return true;
            }
            foreach (var child in _root.EventGraph.Groups.Where(item => item.ParentGroupId == current.Id))
                pending.Push(child);
        }
        return false;
    }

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

    private void AddRepeater(EventRepeaterKind kind)
    {
        var key = "$repeater-" + Guid.NewGuid().ToString("N");
        var x = _camera.X + GraphViewport.Bounds.Width / (2 * _camera.Zoom) - NodeWidth / 2;
        var y = _camera.Y + GraphViewport.Bounds.Height / (2 * _camera.Zoom) - 60;
        Change("Add " + RepeaterLabel(kind) + " event repeater", graph =>
            graph.Nodes.Add(new EventGraphNode { Key = key, Repeater = kind, X = x, Y = y }));
    }

    private void AddConditionRepeater()
    {
        var key = "$condition-" + Guid.NewGuid().ToString("N");
        var x = _camera.X + GraphViewport.Bounds.Width / (2 * _camera.Zoom) - NodeWidth / 2;
        var y = _camera.Y + GraphViewport.Bounds.Height / (2 * _camera.Zoom) - 60;
        Change("Add condition repeater", graph =>
            graph.Nodes.Add(new EventGraphNode { Key = key, CustomConditionName = "Condition", X = x, Y = y }));
    }

    private static string RepeaterLabel(EventRepeaterKind kind) => kind switch
    {
        EventRepeaterKind.PassThrough => "Pass-through",
        EventRepeaterKind.And => "AND",
        EventRepeaterKind.Or => "OR",
        _ => "Unknown repeater"
    };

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

    private void BuildNode(Node node, List<OutputPort> events, List<EventGraphInput> inputs, Point position)
    {
        var stored = _root.EventGraph.GetNode(node.Key);
        var layoutLocked = IsNodeLayoutLocked(node.Key);
        var handlers = HandlerConnections(node.Key);
        var hasPorts = node.Component != null || node.Repeater.HasValue || node.CustomCondition;
        var width = Math.Max(MinNodeWidth, stored?.Width ?? NodeWidth);
        var minimumHeight = 66 + 28 * Math.Max(events.Count,
            inputs.Count + handlers.Count + PayloadConnectionCount(node.Key, inputs)) + ResizeGripSize;
        var height = Math.Max(minimumHeight, stored?.Height ?? minimumHeight);
        var body = new StackPanel();
        var heading = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto"), ColumnSpacing = 4 };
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
                : node.Repeater.HasValue || node.CustomCondition ? RepeaterNodeColor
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
        if (node.Component == null && node.Repeater.HasValue)
        {
            var choices = new List<(string Value, string Label)>
            {
                (null, "Triggering event"),
                ("TypeOEvent", "New TypeOEvent")
            };
            choices.AddRange(node.Repeater == EventRepeaterKind.PassThrough
                ? new[] { ("In", "Input In") }
                : new[] { ("A", "Input A"), ("B", "Input B") });
            List<MenuItem> CreateOutputChoices()
            {
                var items = new List<MenuItem>();
                foreach (var (value, choiceLabel) in choices)
                {
                    var choice = new MenuItem
                    {
                        Header = choiceLabel, ToggleType = MenuItemToggleType.Radio,
                        IsChecked = _root.EventGraph.GetNode(node.Key).RepeaterOutput == value
                    };
                    choice.Click += (_, _) =>
                    {
                        Change("Change repeater output", graph => graph.GetNode(node.Key).RepeaterOutput = value);
                        var selected = _root.EventGraph.GetNode(node.Key).RepeaterOutput;
                        var selectedLabel = choices.FirstOrDefault(entry => entry.Value == selected).Label;
                        foreach (var item in items)
                            item.IsChecked = Equals(item.Header, selectedLabel);
                    };
                    items.Add(choice);
                }
                return items;
            }
            var outputMenu = new MenuItem { Header = "Output event", IsEnabled = !_root.ReadOnly };
            foreach (var choice in CreateOutputChoices())
                outputMenu.Items.Add(choice);
            var outputButton = new Button
            {
                Tag = "Change repeater output", IsEnabled = !_root.ReadOnly,
                Content = new PathIcon
                {
                    Data = Geometry.Parse("M3,5 H15 V7 H3 Z M3,11 H15 V13 H3 Z M3,17 H15 V19 H3 Z M17,9 L22,12 L17,15 Z"),
                    Width = 16, Height = 16
                },
                Padding = new Thickness(4, 0), Width = 26, Height = 24, MinWidth = 0, MinHeight = 0
            };
            const string outputTip = "Change repeater output event";
            ToolTip.SetTip(outputButton, outputTip);
            Avalonia.Automation.AutomationProperties.SetName(outputButton, outputTip);
            var buttonMenu = CreateContextMenu(outputButton, CreateOutputChoices().ToArray());
            buttonMenu.PlacementAnchor = PopupAnchor.BottomLeft;
            buttonMenu.PlacementGravity = PopupGravity.BottomRight;
            outputButton.ContextMenu = buttonMenu;
            outputButton.Click += (_, _) => buttonMenu.Open(outputButton);
            Grid.SetColumn(outputButton, 3);
            heading.Children.Add(outputButton);
            var remove = new MenuItem { Header = "Delete repeater", IsEnabled = !_root.ReadOnly };
            remove.Click += (_, _) => Change("Delete event repeater", graph =>
            {
                graph.Connections.RemoveAll(edge => edge.Source == node.Key || edge.Target == node.Key);
                graph.Nodes.RemoveAll(item => item.Key == node.Key && item.Repeater.HasValue);
                foreach (var group in graph.Groups)
                    group.Nodes.RemoveAll(key => key == node.Key);
            });
            header.ContextMenu = CreateContextMenu(header, outputMenu, remove);
        }
        else if (node.CustomCondition)
        {
            var remove = new MenuItem { Header = "Delete condition repeater", IsEnabled = !_root.ReadOnly };
            remove.Click += (_, _) => Change("Delete condition repeater", graph =>
            {
                graph.Connections.RemoveAll(edge => edge.Source == node.Key || edge.Target == node.Key);
                graph.Nodes.RemoveAll(item => item.Key == node.Key && item.CustomConditionName != null);
                foreach (var group in graph.Groups)
                    group.Nodes.RemoveAll(key => key == node.Key);
            });
            header.ContextMenu = CreateContextMenu(header, remove);
        }
        body.Children.Add(header);
        if (!EventGraph.IsConnectorKey(node.Key) && node.Component != null &&
            !node.Component.IsBasedOn(typeof(TypeOEngine.Typedeaf.Core.LogicStateDefinition)))
        {
            body.Children.Add(new TextBlock { Text = "> New Handle", Height = 28, Padding = new Thickness(6), Foreground = Brushes.LightGreen });
            _inputs[(node.Key, null)] = position + new Vector(0, 50);
        }
        else if (node.Repeater.HasValue)
        {
            var output = _root.EventGraph.GetNode(node.Key).RepeaterOutput;
            var description = output switch
            {
                null => "Output: triggering event",
                "TypeOEvent" => "Output: new TypeOEvent",
                _ => "Output: input " + output
            };
            var outputLabel = new TextBlock
            {
                Text = description, Height = 28, Padding = new Thickness(6), Foreground = Brushes.LightGreen,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            ToolTip.SetTip(outputLabel, description + " (use the header button or right-click the header to change)");
            body.Children.Add(outputLabel);
        }
        else if (node.CustomCondition)
        {
            var name = new TextBox
            {
                Text = stored.CustomConditionName, Height = 28, Padding = new Thickness(6, 2),
                IsReadOnly = _root.ReadOnly
            };
            ToolTip.SetTip(name, "Condition name. Implement " + EventGraphModel.ConditionMethodName(_root, stored) + "() in the component's user source.");
            void SaveName()
            {
                var value = name.Text?.Trim();
                if (string.IsNullOrEmpty(value))
                {
                    ValidationMessage.Text = "A condition name is required.";
                    name.Text = stored.CustomConditionName;
                    return;
                }
                if (value != stored.CustomConditionName)
                    Change("Rename condition repeater", graph => graph.GetNode(node.Key).CustomConditionName = value);
            }
            name.LostFocus += (_, _) => SaveName();
            name.KeyDown += (_, e) =>
            {
                if (e.Key != Key.Enter) return;
                e.Handled = true;
                SaveName();
            };
            body.Children.Add(name);
        }
        else if (node.Component != null)
            body.Children.Add(new TextBlock { Text = "Logic state", Height = 28, Padding = new Thickness(6) });
        else
            body.Children.Add(new TextBlock { Text = "External event source", Height = 28, Padding = new Thickness(6) });
        var rows = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions(hasPorts ? "*,*" : "*")
        };
        var inputPorts = new StackPanel();
        var outputPorts = new StackPanel();
        rows.Children.Add(inputPorts);
        Grid.SetColumn(outputPorts, hasPorts ? 1 : 0);
        rows.Children.Add(outputPorts);
        var inputRow = 0;
        for (var index = 0; index < inputs.Count; index++)
        {
            var input = inputs[index];
            var port = new TextBlock
            {
                Tag = (object)input.Definition ?? input,
                Text = "> " + (input.Label ?? input.Name) + (input.EventType == null ? "" : " : " + ShortName(input.EventType.FullName)),
                Height = 28, Padding = new Thickness(6), Foreground = Brushes.LightGreen,
                Background = Brushes.Transparent, TextTrimming = TextTrimming.CharacterEllipsis
            };
            ToolTip.SetTip(port, (input.Label ?? input.Name) + ": " + (input.EventType?.FullName ?? "Accepts any event payload"));
            _inputs[(node.Key, input.Name)] = position + new Vector(0, 78 + inputRow++ * 28);
            var remove = new MenuItem
            {
                Header = "Disconnect input", IsEnabled = !_root.ReadOnly &&
                    _root.EventGraph.Connections.Any(edge => edge.Target == node.Key && edge.Input == input.Name)
            };
            remove.Click += (_, _) =>
            {
                if (!_root.EventGraph.Connections.Any(edge => edge.Target == node.Key && edge.Input == input.Name)) return;
                Change("Disconnect input", graph =>
                    graph.Connections.RemoveAll(edge => edge.Target == node.Key && edge.Input == input.Name));
            };
            if (_inheritedConnections.Any(edge => edge.Target == node.Key && edge.Input == input.Name))
                ToolTip.SetTip(remove, "Inherited connections are read-only; only connections owned by this graph can be disconnected.");
            port.ContextMenu = CreateContextMenu(port, remove);
            inputPorts.Children.Add(port);
            if (EventGraphPayload.CanConfigure(input.EventType))
                foreach (var connection in AllConnections().Where(edge => edge.Target == node.Key && edge.Input == input.Name))
                {
                    _payloadInputs[connection] = position + new Vector(0, 78 + inputRow++ * 28);
                    inputPorts.Children.Add(CreatePayloadConnector(connection, input));
                }
        }
        for (var index = 0; index < handlers.Count; index++)
        {
            var handler = handlers[index];
            var inherited = _inheritedConnections.Contains(handler);
            var port = new TextBlock
            {
                Tag = handler, Text = "> " + handler.Handler + (inherited ? " (inherited)" : ""), Height = 28, Padding = new Thickness(6),
                Foreground = Brushes.LightGreen, Background = Brushes.Transparent,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            ToolTip.SetTip(port, inherited ? handler.Handler + " (inherited connection; read-only)" : handler.Handler);
            _handlerInputs[handler] = position + new Vector(0, 78 + (inputRow + index) * 28);
            var remove = new MenuItem { Header = "Disconnect handler", IsEnabled = !_root.ReadOnly && !inherited };
            remove.Click += (_, _) =>
            {
                if (inherited) return;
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
        var availableAliases = node.Component?.Template is IServiceEventFilter
            ? AvailableAliases(node.Component) : new List<string>();
        for (var index = 0; index < events.Count; index++)
        {
            var output = events[index];
            var signal = output.Signal;
            var eventName = PortKey(signal, output.Alias);
            var signalKey = EventGraphModel.SignalKey(signal);
            var port = new TextBlock
            {
                Tag = output.Alias.Length == 0 ? signal.Name : signal.Name + ":" + output.Alias,
                Text = output.Alias.Length == 0
                    ? signal.Name + " : " + ShortName(signal.EventType.FullName) + " >"
                    : output.Alias + " - " + signal.Name + " >",
                Height = 28, Padding = new Thickness(6),
                HorizontalAlignment = HorizontalAlignment.Stretch, TextAlignment = TextAlignment.Right,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Background = Brushes.Transparent, Foreground = Brushes.LightSkyBlue
            };
            ToolTip.SetTip(port, signal.Name + (output.Alias.Length == 0 ? "" : " (" + output.Alias + ")") +
                ": " + signal.EventType.FullName + (signal.Global ? " (global)" : " (local)"));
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
                    edge.Signal == signal.Name && edge.EventType == signal.EventType.FullName &&
                    ConnectionAlias(_root.EventGraph, edge) == output.Alias)
            };
            if (_inheritedConnections.Any(edge => edge.Source == node.Key && edge.Signal == signal.Name &&
                edge.EventType == signal.EventType.FullName && ConnectionAlias(_root.EventGraph, edge) == output.Alias))
                ToolTip.SetTip(remove, "Inherited connections are read-only; only connections owned by this graph can be disconnected.");
            remove.Click += (_, _) =>
            {
                if (!_root.EventGraph.Connections.Any(edge => edge.Source == node.Key &&
                    edge.Signal == signal.Name && edge.EventType == signal.EventType.FullName &&
                    ConnectionAlias(_root.EventGraph, edge) == output.Alias)) return;
                Change("Disconnect event", graph => graph.Connections.RemoveAll(edge => edge.Source == node.Key &&
                    edge.Signal == signal.Name && edge.EventType == signal.EventType.FullName &&
                    ConnectionAlias(graph, edge) == output.Alias));
            };
            if (output.Alias.Length != 0 && node.Component?.Template is IServiceEventFilter)
            {
                var owned = stored?.SignalAliasPorts?.GetValueOrDefault(signalKey)?.Contains(output.Alias) == true ||
                    stored?.SignalAliases?.GetValueOrDefault(signalKey) == output.Alias ||
                    _root.EventGraph.Connections.Any(edge => edge.Source == node.Key && edge.Signal == signal.Name &&
                        edge.EventType == signal.EventType.FullName && ConnectionAlias(_root.EventGraph, edge) == output.Alias);
                var removePort = new MenuItem { Header = "Remove alias event", IsEnabled = !_root.ReadOnly && owned };
                if (!owned) ToolTip.SetTip(removePort, "Inherited alias events are read-only.");
                removePort.Click += (_, _) => Change("Remove alias event", graph =>
                {
                    graph.Connections.RemoveAll(edge => edge.Source == node.Key && edge.Signal == signal.Name &&
                        edge.EventType == signal.EventType.FullName && ConnectionAlias(graph, edge) == output.Alias);
                    var target = graph.GetNode(node.Key);
                    if (target?.SignalAliasPorts?.TryGetValue(signalKey, out var selected) == true)
                    {
                        selected.Remove(output.Alias);
                        if (selected.Count == 0) target.SignalAliasPorts.Remove(signalKey);
                        if (target.SignalAliasPorts.Count == 0) target.SignalAliasPorts = null;
                    }
                    if (target?.SignalAliases?.GetValueOrDefault(signalKey) == output.Alias)
                    {
                        target.SignalAliases.Remove(signalKey);
                        if (target.SignalAliases.Count == 0) target.SignalAliases = null;
                    }
                });
                port.ContextMenu = CreateContextMenu(port, remove, removePort);
            }
            else
                port.ContextMenu = CreateContextMenu(port, remove);
            if (output.Alias.Length == 0 && node.Component?.Template is IServiceEventFilter filter && filter.SupportsAliasFilter(signal.Name))
            {
                var existing = stored?.SignalAliasPorts?.GetValueOrDefault(signalKey) ?? new List<string>();
                var legacyAlias = stored?.SignalAliases?.GetValueOrDefault(signalKey);
                var used = existing.Concat(AllConnections().Where(edge => edge.Source == node.Key &&
                    edge.Signal == signal.Name && edge.EventType == signal.EventType.FullName)
                    .Select(edge => ConnectionAlias(_root.EventGraph, edge))).Append(legacyAlias);
                var choices = availableAliases.Except(used, StringComparer.Ordinal).ToList();
                var button = new Button
                {
                    Tag = "AddAlias:" + signal.Name, IsEnabled = !_root.ReadOnly && choices.Count > 0,
                    Content = new PathIcon
                    {
                        Data = Geometry.Parse("M5,0 H7 V5 H12 V7 H7 V12 H5 V7 H0 V5 H5 Z"),
                        Width = 12, Height = 12
                    },
                    Width = 24, Height = 26, MinWidth = 0, MinHeight = 0, Padding = new Thickness(0),
                    HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center
                };
                var tip = choices.Count == 0
                    ? "No more configured aliases are available for this event."
                    : "Add an alias event. Type to filter the available aliases.";
                ToolTip.SetTip(button, tip);
                ToolTip.SetShowOnDisabled(button, true);
                Avalonia.Automation.AutomationProperties.SetName(button, "Add alias for " + signal.Name);
                var search = new TextBox
                {
                    Tag = "AliasSearch:" + signal.Name, Watermark = "Find an alias"
                };
                Avalonia.Automation.AutomationProperties.SetName(search, "Find an alias for " + signal.Name);
                var aliases = new ListBox
                {
                    Tag = "AliasChoices:" + signal.Name, ItemsSource = choices, MaxHeight = 140
                };
                var noMatches = new TextBlock { Text = "No matching aliases.", IsVisible = false };
                var add = new Button
                {
                    Tag = "ConfirmAlias:" + signal.Name, Content = "Add event", IsEnabled = false
                };
                var cancel = new Button { Tag = "CancelAlias:" + signal.Name, Content = "Cancel" };
                var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
                actions.Children.Add(add);
                actions.Children.Add(cancel);
                var editor = new StackPanel { Width = 220, Spacing = 6 };
                editor.Children.Add(new TextBlock { Text = "Add alias event for " + signal.Name });
                editor.Children.Add(search);
                editor.Children.Add(aliases);
                editor.Children.Add(noMatches);
                editor.Children.Add(actions);
                var flyout = new Flyout { Content = editor, Placement = PlacementMode.Right };
                FlyoutBase.SetAttachedFlyout(button, flyout);
                search.TextChanged += (_, _) =>
                {
                    var text = search.Text ?? "";
                    var matches = choices.Where(alias => alias.Contains(text, StringComparison.OrdinalIgnoreCase)).ToList();
                    aliases.ItemsSource = matches;
                    noMatches.IsVisible = matches.Count == 0;
                };
                aliases.SelectionChanged += (_, _) => add.IsEnabled = aliases.SelectedItem is string;
                button.Click += (_, _) =>
                {
                    search.Text = "";
                    aliases.SelectedItem = null;
                    flyout.ShowAt(port);
                    Dispatcher.UIThread.Post(() =>
                    {
                        if (flyout.IsOpen) search.Focus();
                    }, DispatcherPriority.Loaded);
                };
                cancel.Click += (_, _) => flyout.Hide();
                add.Click += (_, _) =>
                {
                    if (aliases.SelectedItem is not string alias || !choices.Contains(alias, StringComparer.Ordinal)) return;
                    flyout.Hide();
                    Change("Add input alias event", graph =>
                    {
                        var target = EnsureNode(graph, node.Key);
                        target.SignalAliasPorts ??= new Dictionary<string, List<string>>(StringComparer.Ordinal);
                        if (!target.SignalAliasPorts.TryGetValue(signalKey, out var selected))
                            target.SignalAliasPorts[signalKey] = selected = new List<string>();
                        if (!selected.Contains(alias, StringComparer.Ordinal)) selected.Add(alias);
                    });
                };
                var row = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*") };
                row.Children.Add(button);
                Grid.SetColumn(port, 1);
                row.Children.Add(port);
                outputPorts.Children.Add(row);
            }
            else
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
        if (node.Component != null)
            header.ContextMenu = CreateComponentContextMenu(header, node.Component, box);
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

    private ContextMenu CreateComponentContextMenu(Control header, Component component, Control body)
    {
        var menu = CreateContextMenu(header);
        menu.PlacementTarget = header;
        var preparing = false;
        var prepared = false;
        menu.Closed += (_, _) =>
        {
            if (ReferenceEquals(_componentMenu, menu)) _componentMenu = null;
        };
        async Task Prepare()
        {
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
                var definition = ReferenceEquals(component, root) ? root :
                    _resources.Get<IComponentProvider>().Load(_project, component.FullName);
                foreach (var emitter in new[] { false, true })
                {
                    var add = new MenuItem
                    {
                        Header = emitter ? "Add event emitter..." : "Add event handler...",
                        IsEnabled = definition is { ReadOnly: false } && definition.Template?.Code is EventComponentCode
                    };
                    if (!add.IsEnabled)
                        ToolTip.SetTip(add, "Events can only be declared on an editable project component definition.");
                    add.Click += async (_, _) => await AddComponentEventDialog(definition, emitter);
                    menu.Items.Add(add);
                }
                if (hook.Menu.Items.Count != 0) menu.Items.Add(new Separator());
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
        }
        menu.Opening += async (_, e) =>
        {
            if (prepared) return;
            e.Cancel = true;
            await Prepare();
        };
        body.ContextRequested += async (_, e) =>
        {
            if (e.Handled || e.Source is Visual source &&
                (ReferenceEquals(source, header) || header.IsVisualAncestorOf(source))) return;
            e.Handled = true;
            menu.PlacementRect = e.TryGetPosition(header, out var point) ? new Rect(point, default(Size)) : null;
            await Prepare();
        };
        return menu;
    }

    private async Task AddComponentEventDialog(Component definition, bool emitter)
    {
        if (TopLevel.GetTopLevel(this) is not Window owner)
        {
            _resources.Get<ILogModel>().Log("An event authoring dialog requires an editor window.");
            return;
        }
        var events = EventGraphModel.EventTypes();
        var name = new TextBox { Name = "EventMemberName", PlaceholderText = "C# member name" };
        var search = new TextBox { Name = "EventTypeSearch", PlaceholderText = "Search event payload types" };
        var types = new ListBox
        {
            Name = "EventPayloadTypes", Height = 220, ItemsSource = events.Select(type => type.FullName).ToList()
        };
        var error = new TextBlock { Foreground = Brushes.OrangeRed, TextWrapping = TextWrapping.Wrap };
        var add = new Button { Name = "AddEventMember", Content = "_Add", IsDefault = true };
        var cancel = new Button { Content = "_Cancel", IsCancel = true };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Spacing = 8 };
        buttons.Children.Add(cancel);
        buttons.Children.Add(add);
        var content = new StackPanel { Margin = new Thickness(16), Spacing = 8 };
        content.Children.Add(new TextBlock { Text = "Component: " + definition.FullName });
        content.Children.Add(new TextBlock { Text = emitter ? "Emitter name" : "Handler name" });
        content.Children.Add(name);
        content.Children.Add(search);
        content.Children.Add(types);
        content.Children.Add(error);
        content.Children.Add(buttons);
        var dialog = new Window
        {
            Title = emitter ? "Add Event Emitter" : "Add Event Handler", Width = 520,
            SizeToContent = SizeToContent.Height, CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, Content = content
        };
        search.TextChanged += (_, _) => types.ItemsSource = events
            .Where(type => type.FullName.Contains(search.Text ?? "", StringComparison.OrdinalIgnoreCase))
            .Select(type => type.FullName).ToList();
        types.SelectionChanged += (_, _) =>
        {
            if (string.IsNullOrWhiteSpace(name.Text) && types.SelectedItem is string selected)
                name.Text = CSharpIdentifier.Sanitize((emitter ? "" : "On") + ShortName(selected));
        };
        cancel.Click += (_, _) => dialog.Close(false);
        add.Click += (_, _) =>
        {
            try
            {
                if (types.SelectedItem is not string payload)
                    throw new InvalidOperationException("Select an event payload type.");
                AddComponentEvent(definition, name.Text?.Trim(), payload, emitter);
                dialog.Close(true);
            }
            catch (InvalidOperationException exception)
            {
                error.Text = exception.Message;
                _resources.Get<ILogModel>().Log(exception.Message);
            }
        };
        await dialog.ShowDialog<bool>(owner);
    }

    private void AddComponentEvent(Component definition, string name, string eventType, bool emitter)
    {
        if (definition == null || definition.ReadOnly || definition.Template?.Code is not EventComponentCode)
            throw new InvalidOperationException("Events can only be declared on an editable project component definition.");
        var before = new EventGraph(definition.EventGraph);
        var after = new EventGraph(before);
        var port = new EventGraphPort { Name = name, EventType = eventType };
        (emitter ? after.Emitters : after.Inputs).Add(port);
        if (!emitter)
            after.Handlers.Add(new EventGraphHandler { Name = EventGraphModel.HandlerMethodName(name), EventType = eventType });
        definition.EventGraph = after;
        try { EventGraphModel.Validate(definition, _project); }
        finally { definition.EventGraph = before; }
        void Apply(EventGraph graph)
        {
            var restored = new EventGraph(graph);
            restored.Handlers.AddRange(definition.EventGraph.Handlers
                .Where(handler => restored.Handlers.All(existing => existing.Name != handler.Name)));
            definition.EventGraph = restored;
            _resources.Get<IComponentProvider>().Save(_project, definition);
            _resources.Get<IProjectModel>().SaveCode(definition.Template.Code);
            _hooks.Shoot(new EventGraphChangedHook { Component = definition });
        }
        var title = emitter ? "Add event emitter" : "Add event handler";
        Apply(after);
        _resources.Get<ICommandHistoryModel>().Record(title, title + " in " + definition.FullName, () => Apply(before), () => Apply(after));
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
        var parent = box == null ? _root : EventGraphModel.FindComponent(_root, (string)box.Tag) ?? _root;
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
            _dragKey != null || _dragMarkerKey != null || _resizeKey != null || _dragGroupId != null ||
            _resizeGroupId != null || _pending != null) return;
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
        if (_dragKey != null || _dragMarkerKey != null || _resizeKey != null || _dragGroupId != null ||
            _resizeGroupId != null || _pending != null) Refresh();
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
        else if (_dragMarkerKey != null)
        {
            _dragMarkerPosition = _nodeStart + (point - _dragStart);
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
        foreach (var edge in _payloadInputs.Keys.Where(edge => edge.Target == key).ToList()) _payloadInputs[edge] += shift;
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
        var dragMarkerKey = _dragMarkerKey;
        var dragMarkerOwner = _dragMarkerOwner;
        var resizeKey = _resizeKey;
        var dragGroupId = _dragGroupId;
        var resizeGroupId = _resizeGroupId;
        var pendingConnection = _pending;
        _dragKey = null;
        _dragMarkerKey = null;
        _dragMarkerOwner = null;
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
        else if (dragMarkerKey != null && _dragMarkerPosition != _nodeStart)
        {
            var owner = _boxes[dragMarkerOwner];
            var offset = _dragMarkerPosition - new Point(Canvas.GetLeft(owner) + owner.Width + 14, Canvas.GetTop(owner) + 38);
            Change("Move hidden event marker", graph =>
            {
                var node = EnsureNode(graph, dragMarkerKey);
                node.HiddenMarkerX = offset.X;
                node.HiddenMarkerY = offset.Y;
            });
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
        foreach (var marker in _hiddenMarkers) GraphCanvas.Children.Remove(marker);
        _hiddenMarkers.Clear();
        if (_root == null) return;
        var markers = new Dictionary<string, Border>();
        var markerCounts = new Dictionary<string, int>();
        string VisibleAncestor(string key)
        {
            while (key.Length > 0)
            {
                var separator = key.LastIndexOf('/');
                key = separator < 0 ? "" : key.Substring(0, separator);
                if (_boxes.ContainsKey(key)) return key;
            }
            return "";
        }
        Point MarkerEndpoint(string key, string owner, bool output)
        {
            if (!markers.TryGetValue(key, out var marker))
            {
                var box = _boxes[owner];
                markerCounts.TryGetValue(owner, out var index);
                markerCounts[owner] = index + 1;
                var stored = _root.EventGraph.GetNode(key);
                var canMove = !_root.ReadOnly && !IsNodeLayoutLocked(owner);
                marker = new Border
                {
                    Tag = "Hidden node marker", Width = 66, Height = 22,
                    Background = new SolidColorBrush(Color.Parse("#252A32")),
                    BorderBrush = Brushes.SlateGray, BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(4), IsHitTestVisible = canMove,
                    ZIndex = _groupBoxes.Count + 2,
                    Child = new TextBlock
                    {
                        Text = "Hidden", Foreground = Brushes.LightGray,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center
                    }
                };
                Avalonia.Automation.AutomationProperties.SetName(marker, "Hidden node");
                if (canMove) ToolTip.SetTip(marker, "Drag to move the hidden node marker.");
                var position = key == _dragMarkerKey ? _dragMarkerPosition
                    : new Point(Canvas.GetLeft(box) + box.Width + 14 + (stored?.HiddenMarkerX ?? 0),
                        Canvas.GetTop(box) + 38 + (stored?.HiddenMarkerY ?? index * 26));
                Canvas.SetLeft(marker, position.X);
                Canvas.SetTop(marker, position.Y);
                marker.PointerPressed += (_, e) =>
                {
                    if (!canMove || _panning || !e.GetCurrentPoint(GraphCanvas).Properties.IsLeftButtonPressed) return;
                    _dragMarkerKey = key;
                    _dragMarkerOwner = owner;
                    _dragStart = e.GetPosition(GraphCanvas);
                    _nodeStart = new Point(Canvas.GetLeft(marker), Canvas.GetTop(marker));
                    _dragMarkerPosition = _nodeStart;
                    e.Pointer.Capture(GraphViewport);
                    e.Handled = true;
                };
                GraphCanvas.Children.Add(marker);
                _hiddenMarkers.Add(marker);
                markers.Add(key, marker);
            }
            return new Point(Canvas.GetLeft(marker) + (output ? marker.Width : 0),
                Canvas.GetTop(marker) + marker.Height / 2);
        }
        var edges = new List<(Point Start, Point End, string SourceGroup, string TargetGroup, bool Inherited)>();
        foreach (var edge in AllConnections())
        {
            var hiddenSource = IsHiddenEndpoint(edge.Source);
            var hiddenTarget = IsHiddenEndpoint(edge.Target);
            var start = default(Point);
            var end = default(Point);
            var alias = ConnectionAlias(_root.EventGraph, edge);
            var outputKey = edge.Signal + ":" + edge.EventType + (alias.Length == 0 ? "" : "\u001f" + alias);
            if (!hiddenSource && !_outputs.TryGetValue((edge.Source, outputKey), out start))
                continue;
            if (!hiddenTarget && !(edge.Input == null
                    ? _handlerInputs.TryGetValue(edge, out end)
                    : _payloadInputs.TryGetValue(edge, out end) || _inputs.TryGetValue((edge.Target, edge.Input), out end)))
                continue;
            var sourceOwner = hiddenSource ? VisibleAncestor(edge.Source) : edge.Source;
            var targetOwner = hiddenTarget ? VisibleAncestor(edge.Target) : edge.Target;
            _collapsedNodes.TryGetValue(sourceOwner, out var sourceGroup);
            _collapsedNodes.TryGetValue(targetOwner, out var targetGroup);
            if (sourceGroup != null && sourceGroup == targetGroup) continue;
            if (hiddenSource && sourceGroup == null) start = MarkerEndpoint(edge.Source, sourceOwner, true);
            if (hiddenTarget && targetGroup == null) end = MarkerEndpoint(edge.Target, targetOwner, false);
            edges.Add((start, end, sourceGroup, targetGroup, _inheritedConnections.Contains(edge)));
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
            DrawLine(start, end, edge.Inherited);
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

    private void DrawLine(Point start, Point end, bool inherited = false)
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
        if (inherited) line.StrokeDashArray = new Avalonia.Collections.AvaloniaList<double> { 4, 3 };
        _lines.Add(line);
        GraphCanvas.Children.Insert(_groupBoxes.Count, line);
    }

    private void Connect(string source, string signalKey, string target, string input = null)
    {
        var separator = signalKey.IndexOf('\u001f');
        var alias = separator < 0 ? "" : signalKey.Substring(separator + 1);
        if (separator >= 0) signalKey = signalKey.Substring(0, separator);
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
                edge.EventType == eventType && ConnectionAlias(graph, edge) == alias &&
                edge.Target == target && edge.Input == input)) return;
            var storedAlias = alias.Length != 0 || graph.GetNode(source)?.SignalAliases?.ContainsKey(signalKey) == true
                ? alias : null;
            if (input != null)
            {
                graph.Connections.Add(new EventConnection
                {
                    Source = source, Signal = signal.Name, SourceAlias = storedAlias, EventType = eventType, Target = target, Input = input
                });
                return;
            }
            var name = CSharpIdentifier.Sanitize("On_" + Display(source) + "_" + signal.Name +
                (alias.Length == 0 ? "" : "_" + alias) + "_" + Display(target));
            var handler = name;
            for (var index = 2; graph.Connections.Any(edge => edge.Handler == handler) || graph.Handlers.Any(item => item.Name == handler); index++) handler = name + index;
            graph.Connections.Add(new EventConnection { Source = source, Signal = signal.Name, SourceAlias = storedAlias, EventType = eventType, Target = target, Handler = handler });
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
        foreach (var repeater in after.Nodes.Where(node => node.Repeater.HasValue))
        {
            var previous = before.GetNode(repeater.Key);
            if (previous?.Repeater == null) continue;
            var incoming = after.Connections.Where(edge => edge.Target == repeater.Key)
                .Select(edge => (edge.Input, edge.EventType)).OrderBy(edge => edge.Input).ThenBy(edge => edge.EventType);
            var previousIncoming = before.Connections.Where(edge => edge.Target == repeater.Key)
                .Select(edge => (edge.Input, edge.EventType)).OrderBy(edge => edge.Input).ThenBy(edge => edge.EventType);
            if (previous.RepeaterOutput == repeater.RepeaterOutput && incoming.SequenceEqual(previousIncoming)) continue;
            if (!after.Connections.Any(edge => edge.Source == repeater.Key)) continue;
            Type outputType;
            try { outputType = EventGraphModel.RepeaterEventType(after, repeater); }
            catch (InvalidOperationException exception)
            {
                ValidationMessage.Text = exception.Message;
                _resources.Get<ILogModel>().Log(exception.Message);
                return;
            }
            if (after.Connections.Any(edge => edge.Source == repeater.Key && edge.EventType != outputType?.FullName))
            {
                ValidationMessage.Text = "Disconnect the repeater's output connections before changing its output event type.";
                _resources.Get<ILogModel>().Log(ValidationMessage.Text);
                return;
            }
        }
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
