using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.VisualTree;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using TypeD.Models.Data;
using TypeD.Models.Data.Hooks;
using TypeD.Models.Interfaces;
using TypeD.Models.Providers.Interfaces;
using TypeDCore.Code.Entity;
using TypeDCore.Code.Scene;
using TypeDCore.Components;
using TypeDCore.View.Panels;
using TypeOEngine.Typedeaf.Core.Engine;
using TypeOEngine.Typedeaf.Core.Engine.Events;
using TypeOEngine.Typedeaf.Core.Attributes;
using TypeOEngine.Typedeaf.Core.Entities;
using TypeOEngine.Typedeaf.Core.Interfaces;

namespace TypeOCoreTest;

[Collection("EditorStaticResources")]
public class EventGraphTests
{
    [Fact]
    public void SavingAddsHandlerStubsOnceAndKeepsDisconnectedImplementationsValid()
    {
        var root = Definition("WithHandlers");
        root.EventGraph.Connections.Add(new EventConnection
        {
            Source = EventGraph.GlobalKey, Handler = "OnStarted", EventType = typeof(GameStartedEvent).FullName
        });
        root.EventGraph.Handlers.Add(new EventGraphHandler { Name = "OnStarted", EventType = typeof(GameStartedEvent).FullName });
        var directory = Path.Combine(Path.GetTempPath(), "TypeOEventHandlers-" + Guid.NewGuid().ToString("N"));
        var project = ComponentCreationTests.MakeProject();
        typeof(Project).GetProperty(nameof(Project.Location)).SetValue(project, directory);
        var code = new EntityCode(root);
        typeof(TypeD.Code.Codalyzer).GetProperty("Project").SetValue(code, project);
        try
        {
            code.Init();
            code.Generate();
            code.Save();
            var userCode = File.ReadAllText(code.FilePath());
            Assert.Contains("partial void OnStarted(", userCode);
            code.Save();
            Assert.Equal(userCode, File.ReadAllText(code.FilePath()));
            root.EventGraph.Connections.Clear();
            code.Generate();
            code.Save();
            Assert.Equal(userCode, File.ReadAllText(code.FilePath()));
            var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES"))
                .Split(Path.PathSeparator).Select(path => MetadataReference.CreateFromFile(path))
                .Append(MetadataReference.CreateFromFile(typeof(Entity).Assembly.Location));
            var compilation = CSharpCompilation.Create("DisconnectedHandlers",
                new[] { userCode, File.ReadAllText(code.FilePathTypeD()) }.Select(source => CSharpSyntaxTree.ParseText(source)),
                references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
            using var output = new MemoryStream();
            var result = compilation.Emit(output);
            Assert.True(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GeneratedConnectionsCompileAndHandleChildAndGlobalEvents(bool nested)
    {
        var owner = Definition("Owner", runtimeBase: typeof(SignalGraphEntity));
        var child = Definition("Child", runtimeBase: typeof(SignalGraphEntity));
        WithID(child, "child");
        var sourceKey = nested ? "container/child" : "child";
        if (nested)
        {
            var container = CoreComponent.EntityComponent();
            WithID(container, "container");
            container.Children.Add(child);
            owner.Children.Add(container);
        }
        else owner.Children.Add(child);
        var ping = typeof(EventSystemTests.Ping).FullName;
        owner.EventGraph.Connections.AddRange(new[]
        {
            new EventConnection { Source = sourceKey, Signal = "Pulse", Target = "", EventType = ping, Handler = "OnChild" },
            new EventConnection { Source = sourceKey, Signal = "GenericPulse", EventType = typeof(GenericGraphEvent<int>).FullName, Handler = "OnGeneric" },
            new EventConnection { Source = EventGraph.GlobalKey, Signal = "GlobalPulse", Target = sourceKey, EventType = ping, Handler = "OnGlobal" },
            new EventConnection { Source = sourceKey, Signal = "Pulse", Target = sourceKey, EventType = ping, Input = "Receive" },
            new EventConnection { Source = sourceKey, Signal = "OtherPulse", EventType = ping, Input = "Pause" },
            new EventConnection { Source = sourceKey, Signal = "GenericPulse", EventType = typeof(GenericGraphEvent<int>).FullName, Input = "Unpause" }
        });
        var (ownerUser, ownerGenerated) = new TestCode(owner).Output();
        var (childUser, childGenerated) = new TestCode(child).Output();
        var handlers = """
            namespace GraphGame
            {
                partial class Owner
                {
                    public int Calls { get; private set; }
                    partial void OnChild(global::TypeOCoreTest.EventSystemTests.Ping e) { Calls += 1; }
                    partial void OnGeneric(global::TypeOCoreTest.GenericGraphEvent<int> e) { Calls += 10000; }
                    partial void OnGlobal(Child target, global::TypeOCoreTest.EventSystemTests.Ping e)
                    {
                        if (target.ID != "child") throw new System.Exception("Wrong target");
                        Calls += 10;
                    }
                }
            }
            """;
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES"))
            .Split(Path.PathSeparator).Select(path => MetadataReference.CreateFromFile(path))
            .Append(MetadataReference.CreateFromFile(typeof(Entity).Assembly.Location))
            .Append(MetadataReference.CreateFromFile(typeof(EventSystemTests).Assembly.Location));
        var compilation = CSharpCompilation.Create("GraphGame" + Guid.NewGuid().ToString("N"),
            new[] { ownerUser, ownerGenerated, childUser, childGenerated, handlers }.Select(source => CSharpSyntaxTree.ParseText(source)),
            references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var output = new MemoryStream();
        var result = compilation.Emit(output);
        Assert.True(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
        var type = Assembly.Load(output.ToArray()).GetType("GraphGame.Owner", true);
        var engine = (TypeO)TypeO.Create<EventSystemTests.EventGame>("Graph codegen");
        engine.Start();
        try
        {
            var scene = ((EventSystemTests.EventGame)engine.Context.Game).Scene;
            var parent = scene.Entities.Create<EventSystemTests.Node>("parent");
            var instance = parent.Entities.Create(type, "owner");
            var source = ((Entity)instance).Entities.GetEntityByID<SignalGraphEntity>(
                ((TypeOEngine.Typedeaf.Core.Engine.Interfaces.IHasParent)instance).FullParentPath + instance.ID + "/" + sourceKey);
            source.Events.GetSignal<EventSystemTests.Ping>("Pulse").Emit(new EventSystemTests.Ping());
            source.Events.GetSignal<GenericGraphEvent<int>>("GenericPulse").Emit(new GenericGraphEvent<int>());
            source.Events.GetSignal<EventSystemTests.Ping>("GlobalPulse").Emit(new EventSystemTests.Ping());
            parent.Pulse.Emit(new EventSystemTests.Ping());
            var sibling = parent.Entities.Create<EventSystemTests.Node>("sibling");
            sibling.Pulse.Emit(new EventSystemTests.Ping());
            var ignoredSibling = parent.Entities.Create<EventSystemTests.Node>("other");
            ignoredSibling.Pulse.Emit(new EventSystemTests.Ping());
            Assert.Equal(10011, type.GetProperty("Calls").GetValue(instance));
            Assert.Equal(1, source.InputCalls);
            source.Events.GetSignal<EventSystemTests.Ping>("OtherPulse").Emit(new EventSystemTests.Ping());
            Assert.True(((IUpdatable)instance).Pause);
            source.Events.GetSignal<GenericGraphEvent<int>>("GenericPulse").Emit(new GenericGraphEvent<int>());
            Assert.False(((IUpdatable)instance).Pause);
            Assert.Equal(20011, type.GetProperty("Calls").GetValue(instance));
            instance.Remove();
            parent.Entities.ProcessRemovals();
            parent.GlobalPulse.Emit(new EventSystemTests.Ping());
            Assert.Equal(20011, type.GetProperty("Calls").GetValue(instance));
        }
        finally { engine.Context.Exit(); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GeneratedSceneConnectionsResolveStackEntitiesDrawablesAndData(bool drawableInStack)
    {
        var owner = Definition("SceneOwner", scene: true);
        var stack = CoreComponent.DrawStackComponent();
        WithID(stack, "stack");
        var entity = new Component
        {
            ClassName = nameof(SignalGraphEntity), Namespace = typeof(SignalGraphEntity).Namespace,
            BaseInheritedComponent = CoreComponent.EntityComponent()
        };
        WithID(entity, "entity");
        var data = new Component
        {
            ClassName = nameof(SignalGraphData), Namespace = typeof(SignalGraphData).Namespace,
            BaseInheritedComponent = CoreComponent.EntityDataComponent()
        };
        WithID(data, "data");
        var drawable = new Component
        {
            ClassName = nameof(SignalGraphDrawable), Namespace = typeof(SignalGraphDrawable).Namespace,
            BaseInheritedComponent = CoreComponent.DrawableComponent()
        };
        WithID(drawable, "drawable");
        entity.Children.Add(data);
        stack.Children.Add(entity);
        (drawableInStack ? stack.Children : owner.Children).Add(drawable);
        owner.Children.Add(stack);
        var ping = typeof(EventSystemTests.Ping).FullName;
        var drawableKey = drawableInStack ? "stack/drawable" : "drawable";
        owner.EventGraph.Connections.AddRange(new[]
        {
            new EventConnection { Signal = "ChildAdded", Target = "stack/entity/data", Input = "Receive", EventType = typeof(ChildAddedEvent).FullName },
            new EventConnection { Source = EventGraph.GlobalKey, Signal = "GlobalPulse", Target = "stack/entity/data", Input = "Receive", EventType = ping },
            new EventConnection { Source = "stack/entity", Signal = "Pulse", Target = drawableKey, Input = "Hide", EventType = ping }
        });
        var (user, generated) = new TestSceneCode(owner).Output();
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES"))
            .Split(Path.PathSeparator).Select(path => MetadataReference.CreateFromFile(path))
            .Append(MetadataReference.CreateFromFile(typeof(Entity).Assembly.Location))
            .Append(MetadataReference.CreateFromFile(typeof(SignalGraphEntity).Assembly.Location));
        var compilation = CSharpCompilation.Create("StackGraph" + Guid.NewGuid().ToString("N"),
            new[] { user, generated }.Select(source => CSharpSyntaxTree.ParseText(source)), references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var output = new MemoryStream();
        var result = compilation.Emit(output);
        Assert.True(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
        var type = Assembly.Load(output.ToArray()).GetType("GraphGame.SceneOwner", true);
        var engine = (TypeO)TypeO.Create<EventSystemTests.EventGame>("Stack graph codegen");
        engine.Start();
        try
        {
            var scene = engine.Context.Game.Scenes.SetScene(type);
            var source = scene.Entities.GetEntityByID<SignalGraphEntity>(scene.ID + "/stack/entity");
            var target = source.GetDataByID<SignalGraphData>("data");
            var drawableManager = drawableInStack ? scene.GetDrawStack("stack").DrawableManager : scene.Drawables;
            var targetDrawable = drawableManager.GetDrawableByID<SignalGraphDrawable>(scene.ID + "/" + drawableKey);
            scene.ChildAdded.Emit(new ChildAddedEvent(scene, source));
            source.GlobalPulse.Emit(new EventSystemTests.Ping());
            Assert.Equal(2, target.Calls);
            Assert.False(targetDrawable.Hidden);
            source.Pulse.Emit(new EventSystemTests.Ping());
            Assert.True(targetDrawable.Hidden);
            Assert.Equal(2, target.Calls);
        }
        finally { engine.Context.Exit(); }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CanvasConnectionsSupportUndoRedoAndDetachHooks(bool navigateCamera)
    {
        await AvaloniaTestSession.Run(() =>
        {
            var project = ComponentCreationTests.MakeProject();
            var root = Definition("Root", scene: true, runtimeBase: typeof(SignalGraphScene));
            var child = Definition("Child", runtimeBase: typeof(SignalGraphEntity));
            WithID(child, "child");
            child.Properties.Add(new Property { Name = "Name", Type = typeof(string), Value = "Player" });
            root.Children.Add(child);
            typeof(Component).GetProperty(nameof(Component.ParentComponent)).SetValue(child, root);
            var nested = Definition("Nested");
            WithID(nested, "nested");
            child.Children.Add(nested);
            typeof(Component).GetProperty(nameof(Component.ParentComponent)).SetValue(nested, child);
            root.EventGraph.Nodes.Add(new EventGraphNode
            {
                Key = "", X = 30, Y = 30, Events = new List<string> { typeof(GameStartedEvent).FullName }
            });
            root.EventGraph.Nodes.Add(new EventGraphNode { Key = "child", X = 380, Y = 30 });
            var hooks = (IHookModel)Activator.CreateInstance(typeof(Component).Assembly.GetType("TypeD.Models.HookModel", true));
            var history = (ICommandHistoryModel)Activator.CreateInstance(typeof(Component).Assembly.GetType("TypeD.Models.CommandHistoryModel", true));
            var saves = 0;
            var codeGenerations = 0;
            var provider = Proxy<IComponentProvider>((method, args) =>
            {
                if (method.Name == "Save") saves++;
                if (method.Name == "CreateInstance")
                {
                    var copy = Definition(((Component)args[1]).ClassName);
                    WithID(copy, "");
                    return copy;
                }
                return null;
            });
            var componentModel = (IComponentModel)Activator.CreateInstance(typeof(Component).Assembly.GetType("TypeD.Models.ComponentModel", true));
            var registry = (IEditorCommandRegistry)Activator.CreateInstance(typeof(Component).Assembly.GetType("TypeD.Models.EditorCommandRegistry", true));
            var projects = Proxy<IProjectModel>((method, _) => { if (method.Name == "SaveCode") codeGenerations++; return null; });
            var selection = (INodeSelectionModel)Activator.CreateInstance(typeof(Component).Assembly.GetType("TypeD.Models.NodeSelectionModel", true));
            var iconPath = System.IO.Path.GetFullPath(System.IO.Path.Combine(AppContext.BaseDirectory,
                "..", "..", "..", "Mock", "Content", "texture.png"));
            Assert.True(System.IO.File.Exists(iconPath));
            var icons = Proxy<IIconModel>((method, args) =>
            {
                if (method.Name != "GetPath") return null;
                Assert.Same(project, args[0]);
                return iconPath;
            });
            var clipboardReads = 0;
            Task clipboardRead = Task.CompletedTask;
            var clipboard = Proxy<INodeClipboardModel>((method, _) =>
            {
                if (method.Name != "RefreshAsync") return null;
                clipboardReads++;
                return clipboardRead;
            });
            var resources = Proxy<IResourceModel>((method, _) =>
            {
                var service = method.GetGenericArguments()[0];
                if (service == typeof(IHookModel)) return hooks;
                if (service == typeof(ICommandHistoryModel)) return history;
                if (service == typeof(INodeSelectionModel)) return selection;
                if (service == typeof(IIconModel)) return icons;
                if (service == typeof(INodeClipboardModel)) return clipboard;
                if (service == typeof(IComponentProvider)) return provider;
                if (service == typeof(IProjectModel)) return projects;
                if (service == typeof(IComponentModel)) return componentModel;
                if (service == typeof(IEditorCommandRegistry)) return registry;
                if (service == typeof(ISettingModel)) return Proxy<ISettingModel>((_, _) => null);
                if (service == typeof(IUINotifyModel)) return Proxy<IUINotifyModel>((_, _) => null);
                if (service == typeof(ILogModel)) return Proxy<ILogModel>((_, _) => null);
                throw new InvalidOperationException(service.Name);
            });
            componentModel.Init(resources);
            registry.Init(resources);
            selection.Init(resources);
            using var selectionLifetime = (IDisposable)selection;
            hooks.Shoot(new ComponentFocusHook { Project = project, Component = root, Root = true });
            hooks.Shoot(new ComponentFocusHook
            {
                Project = project, Component = child, Root = false, Selection = new[] { root, child }
            });
            Component expectedMenuComponent = null;
            var menuRequests = 0;
            var menuClicks = 0;
            hooks.AddHook<ComponentContextMenuHook>(hook =>
            {
                Assert.Same(project, hook.Project);
                Assert.Same(root, hook.OpenedComponent);
                Assert.Same(expectedMenuComponent, hook.SelectedComponent);
                Assert.Same(expectedMenuComponent, selection.SelectedNode);
                Assert.True(selection.IsComponentExplorerActive);
                menuRequests++;
                hook.Menu.Items.Add(new TypeD.View.MenuItem
                {
                    Name = "Explorer action", ClickParameter = "LoadedProject",
                    Click = parameter =>
                    {
                        Assert.Same(project, parameter);
                        menuClicks++;
                    }
                });
            });
            var resourceProperty = typeof(TypeD.ViewModel.ViewModelBase).GetProperty("ResourceModel");
            var previousResources = resourceProperty.GetValue(null);
            resourceProperty.SetValue(null, resources);
            using var panel = new EventsPanel(project, resources);
            Application.Current.Styles.Add(new Avalonia.Themes.Fluent.FluentTheme());
            var window = new Window { Width = 1300, Height = 800, Content = panel };
            window.Show();
            window.UpdateLayout();
            try
            {
                var canvas = panel.FindControl<Canvas>("GraphCanvas");
                var viewport = panel.FindControl<Border>("GraphViewport");
                Assert.Null(panel.FindControl<ComboBox>("ConnectionPicker"));
                Assert.Null(panel.FindControl<TextBox>("HandlerStub"));
                Assert.DoesNotContain(panel.GetVisualDescendants().OfType<Button>(),
                    button => Equals(button.Content, "Remove connection"));
                void CheckGrid()
                {
                    var minor = panel.FindControl<Avalonia.Controls.Shapes.Path>("MinorGrid");
                    var major = panel.FindControl<Avalonia.Controls.Shapes.Path>("MajorGrid");
                    Assert.False(minor.IsHitTestVisible);
                    Assert.False(major.IsHitTestVisible);
                    var transform = canvas.RenderTransform.Value;
                    var spacing = 32 * transform.M11;
                    while (spacing < 16) spacing *= 2;
                    var x = (transform.M31 % spacing + spacing) % spacing;
                    var y = (transform.M32 % spacing + spacing) % spacing;
                    var pen = new Avalonia.Media.Pen(Avalonia.Media.Brushes.White, 1);
                    Assert.True(minor.Data.StrokeContains(pen, new Point(x, y + spacing / 2)));
                    Assert.True(minor.Data.StrokeContains(pen, new Point(x + spacing / 2, y)));
                    Assert.False(minor.Data.StrokeContains(pen, new Point(x + spacing / 2, y + spacing / 2)));
                    var majorSpacing = spacing * 5;
                    var majorX = (transform.M31 % majorSpacing + majorSpacing) % majorSpacing;
                    Assert.True(major.Data.StrokeContains(pen, new Point(majorX, 10)));
                    Assert.Equal(viewport.Bounds.Width, minor.Data.Bounds.Width, 8);
                    Assert.Equal(viewport.Bounds.Height, minor.Data.Bounds.Height, 8);
                }
                CheckGrid();
                if (!navigateCamera)
                {
                    using var frame = window.CaptureRenderedFrame();
                    Assert.NotNull(frame);
                    using var buffer = frame.Lock();
                    int Pixel(Point point)
                    {
                        var position = viewport.TranslatePoint(point, window).Value * window.RenderScaling;
                        return System.Runtime.InteropServices.Marshal.ReadInt32(buffer.Address,
                            (int)Math.Round(position.Y) * buffer.RowBytes + (int)Math.Round(position.X) * 4);
                    }
                    Assert.NotEqual(Pixel(new Point(10, 10)), Pixel(new Point(32, 10)));
                    Assert.NotEqual(Pixel(new Point(32, 10)), Pixel(new Point(160, 10)));
                    window.Height = 900;
                    window.UpdateLayout();
                    CheckGrid();
                    window.Height = 800;
                    window.UpdateLayout();
                }
                Assert.Null(panel.FindControl<ComboBox>("NodePicker"));
                Assert.Null(panel.FindControl<TextBlock>("Title"));
                Assert.Equal(4, canvas.Children.OfType<Border>().Count());
                List<string> Labels() => canvas.Children.OfType<Border>()
                    .Select(box => box.GetVisualDescendants().OfType<TextBlock>().First().Text).ToList();
                var labels = Labels();
                Assert.Contains(labels, label => label.StartsWith("Player : Child", StringComparison.Ordinal));
                Assert.Contains(labels, label => label.StartsWith("Nested : Nested", StringComparison.Ordinal));
                child.Name = "Hero";
                hooks.Shoot(new PropertyChangedHook
                {
                    Component = child, Property = child.Properties.Single(property => property.Name == "Name")
                });
                Assert.Contains(Labels(), label => label.StartsWith("Hero : Child", StringComparison.Ordinal));
                Border Box(string key) => canvas.Children.OfType<Border>().Single(box => Equals(box.Tag, key));
                Border Header(string key) => Box(key).GetVisualDescendants().OfType<Border>()
                    .Single(border => border.Child is Grid grid && grid.Children.OfType<Button>().Any());
                void CheckIcon(string key, Component component)
                {
                    window.UpdateLayout();
                    var heading = Assert.IsType<Grid>(Header(key).Child);
                    var icon = Assert.Single(heading.Children.OfType<Image>());
                    Assert.Same(TypeD.Models.IconCache.Get(project, component.ResolvedIcon), icon.Source);
                    Assert.NotNull(icon.Source);
                    var name = Assert.Single(heading.Children.OfType<TextBlock>());
                    Assert.True(icon.Bounds.Right <= name.Bounds.Left);
                }
                CheckIcon("", root);
                CheckIcon("child", child);
                CheckIcon("child/nested", nested);
                child.BaseInheritedComponent.Icon = "inherited.png";
                hooks.Shoot(new ComponentIconChangedHook { Project = project, Component = child.BaseInheritedComponent });
                CheckIcon("child", child);
                List<string> Ports(string key) => Box(key).GetVisualDescendants().OfType<TextBlock>()
                    .Select(block => block.Tag).OfType<string>().ToList();
                Avalonia.Media.Color TitleColor(string key) => Assert.IsAssignableFrom<Avalonia.Media.ISolidColorBrush>(
                    Box(key).GetVisualDescendants().OfType<Border>()
                        .Single(border => border.Child is Grid grid && grid.Children.OfType<Button>().Any()).Background).Color;
                void Resize(string key, Vector delta, bool cancel = false)
                {
                    window.UpdateLayout();
                    var grip = Box(key).GetVisualDescendants().OfType<Border>().Single(border => Equals(border.Tag, "Resize node"));
                    var point = grip.TranslatePoint(new Point(grip.Bounds.Width / 2, grip.Bounds.Height / 2), window).Value;
                    IPointer pointer = null;
                    EventHandler<PointerPressedEventArgs> pressed = (_, e) => pointer = e.Pointer;
                    window.MouseMove(point, RawInputModifiers.None);
                    window.AddHandler(InputElement.PointerPressedEvent, pressed, Avalonia.Interactivity.RoutingStrategies.Tunnel, true);
                    window.MouseDown(point, MouseButton.Left, RawInputModifiers.None);
                    window.RemoveHandler(InputElement.PointerPressedEvent, pressed);
                    window.MouseMove(point + delta, RawInputModifiers.LeftMouseButton);
                    if (cancel)
                    {
                        Assert.NotNull(pointer);
                        pointer.Capture(null);
                    }
                    window.MouseUp(point + delta, MouseButton.Left, RawInputModifiers.None);
                    window.UpdateLayout();
                }
                void Toggle(string key)
                {
                    window.UpdateLayout();
                    var button = Box(key).GetVisualDescendants().OfType<Button>().Single();
                    var connectedOnly = root.EventGraph.GetNode(key)?.ConnectedEventsOnly == true;
                    var icon = Assert.IsType<PathIcon>(button.Content);
                    Assert.StartsWith(connectedOnly ? "Showing connected events only." : "Showing all available events.",
                        Assert.IsType<string>(ToolTip.GetTip(button)));
                    var point = button.TranslatePoint(new Point(button.Bounds.Width / 2, button.Bounds.Height / 2), window).Value;
                    window.MouseMove(point, RawInputModifiers.None);
                    window.MouseDown(point, MouseButton.Left, RawInputModifiers.None);
                    Assert.True(button.IsPressed, $"Button {button.Content} at {point} did not receive the mouse press.");
                    window.MouseUp(point, MouseButton.Left, RawInputModifiers.None);
                    var updated = Box(key).GetVisualDescendants().OfType<Button>().Single();
                    Assert.StartsWith(connectedOnly ? "Showing all available events." : "Showing connected events only.",
                        Assert.IsType<string>(ToolTip.GetTip(updated)));
                    Assert.NotEqual(icon.Data.Bounds, Assert.IsType<PathIcon>(updated.Content).Data.Bounds);
                }
                var availablePorts = Ports("");
                var childPorts = Ports("child");
                Assert.NotEqual(TitleColor(""), TitleColor("child"));
                Assert.Equal(TitleColor("child"), TitleColor("child/nested"));
                Assert.Equal(new[] { "ChildAdded", "ChildRemoved", "Pulse", "SceneChanged" }, availablePorts);
                Assert.Contains("Pulse", childPorts);
                Assert.Contains("OtherPulse", childPorts);
                Assert.Contains("GlobalPulse", childPorts);
                Assert.DoesNotContain("Unexposed", childPorts);
                Assert.DoesNotContain("PrivatePulse", childPorts);
                Assert.DoesNotContain("Pulse", Ports("child/nested"));
                Toggle("");
                Assert.Empty(Ports(""));
                Assert.Equal(childPorts, Ports("child"));
                Assert.True(root.EventGraph.GetNode("").ConnectedEventsOnly);
                Assert.True(history.Undo());
                Assert.Equal(availablePorts, Ports(""));
                Assert.False(root.EventGraph.GetNode("").ConnectedEventsOnly);
                var initialSaves = saves;
                Point WindowPoint(Point point) => canvas.TranslatePoint(point, window).Value;
                if (navigateCamera)
                {
                    var anchor = WindowPoint(new Point(400, 200));
                    window.MouseWheel(anchor, new Vector(0, -2), RawInputModifiers.None);
                    window.UpdateLayout();
                    Assert.Equal(anchor.X, WindowPoint(new Point(400, 200)).X, 8);
                    Assert.Equal(anchor.Y, WindowPoint(new Point(400, 200)).Y, 8);
                    Assert.Equal(Math.Pow(1.15, -2), canvas.RenderTransform.Value.M11, 8);
                    CheckGrid();
                    window.MouseWheel(anchor, new Vector(0, 1), RawInputModifiers.None);
                    Assert.Equal(1 / 1.15, canvas.RenderTransform.Value.M11, 8);
                    window.MouseWheel(anchor, new Vector(0, -1), RawInputModifiers.None);
                    var panStart = WindowPoint(new Point(100, 45));
                    var beforePan = WindowPoint(new Point(30, 30));
                    window.MouseDown(panStart, MouseButton.Middle, RawInputModifiers.None);
                    foreach (var delta in new[] { new Vector(-5000, -4000), new Vector(5000, 4000), new Vector(60, 40) })
                    {
                        window.MouseMove(panStart + delta, RawInputModifiers.MiddleMouseButton);
                        var afterPan = WindowPoint(new Point(30, 30));
                        Assert.Equal(beforePan.X + delta.X, afterPan.X, 8);
                        Assert.Equal(beforePan.Y + delta.Y, afterPan.Y, 8);
                        CheckGrid();
                    }
                    window.MouseUp(panStart + new Vector(60, 40), MouseButton.Middle, RawInputModifiers.None);
                    var background = panel.FindControl<Border>("GraphViewport").TranslatePoint(new Point(500, 200), window).Value;
                    var beforeBackgroundPan = WindowPoint(new Point(30, 30));
                    foreach (var delta in new[] { new Vector(3000, 3000), new Vector(-3000, -3000) })
                    {
                        window.MouseDown(background, MouseButton.Middle, RawInputModifiers.None);
                        window.MouseMove(background + delta, RawInputModifiers.MiddleMouseButton);
                        window.MouseUp(background + delta, MouseButton.Middle, RawInputModifiers.None);
                    }
                    Assert.Equal(beforeBackgroundPan.X, WindowPoint(new Point(30, 30)).X, 8);
                    Assert.Equal(beforeBackgroundPan.Y, WindowPoint(new Point(30, 30)).Y, 8);
                    Assert.Equal(30, root.EventGraph.GetNode("").X);
                    Assert.Equal(30, root.EventGraph.GetNode("").Y);
                    Assert.False(history.CanUndo);
                    Assert.Equal(initialSaves, saves);
                    var previousZoom = canvas.RenderTransform.Value.M11;
                    window.MouseWheel(anchor, new Vector(0, -100), RawInputModifiers.None);
                    Assert.Equal(TypeD.View.Viewer.ViewerCamera.MinZoom, canvas.RenderTransform.Value.M11, 8);
                    CheckGrid();
                    window.MouseWheel(anchor, new Vector(0,
                        Math.Log(previousZoom / canvas.RenderTransform.Value.M11) / Math.Log(1.15)), RawInputModifiers.None);
                    CheckGrid();
                }
                var output = WindowPoint(new Point(270, 108));
                var input = WindowPoint(new Point(400, 80));
                window.MouseDown(output, MouseButton.Left, RawInputModifiers.None);
                window.MouseMove(input, RawInputModifiers.LeftMouseButton);
                window.MouseUp(input, MouseButton.Left, RawInputModifiers.None);
                var connection = Assert.Single(root.EventGraph.Connections);
                Assert.Equal("", connection.Source);
                Assert.Equal("child", connection.Target);
                Assert.Single(canvas.Children.OfType<Avalonia.Controls.Shapes.Path>());
                Assert.True(history.Undo());
                Assert.Empty(root.EventGraph.Connections);
                Assert.Single(root.EventGraph.Handlers);
                Assert.True(history.Redo());
                Assert.Single(root.EventGraph.Connections);
                Assert.Equal(initialSaves + 3, saves);
                Assert.Equal(initialSaves + 3, codeGenerations);
                Toggle("");
                Assert.Equal(connection.Signal, Assert.Single(Ports("")));
                Assert.Equal(childPorts, Ports("child"));
                Assert.Single(canvas.Children.OfType<Avalonia.Controls.Shapes.Path>());
                Assert.Single(root.EventGraph.Connections);
                Toggle("");
                Assert.Equal(availablePorts, Ports(""));
                Assert.True(history.Undo());
                Assert.Equal(connection.Signal, Assert.Single(Ports("")));
                Assert.True(history.Redo());
                Assert.Equal(availablePorts, Ports(""));
                window.UpdateLayout();
                var resizeZoom = canvas.RenderTransform.Value.M11;
                var originalSize = Box("").Bounds.Size;
                var originalChildSize = Box("child").Bounds.Size;
                var beforeResizeSaves = saves;
                Resize("", new Vector(64, 48));
                Assert.Equal(originalSize.Width + 64 / resizeZoom, root.EventGraph.GetNode("").Width.Value, 8);
                Assert.Equal(originalSize.Height + 48 / resizeZoom, root.EventGraph.GetNode("").Height.Value, 8);
                Assert.Equal(30, root.EventGraph.GetNode("").X);
                Assert.Equal(30, root.EventGraph.GetNode("").Y);
                Assert.Equal(originalChildSize, Box("child").Bounds.Size);
                Assert.Equal(availablePorts, Ports(""));
                Assert.Equal(beforeResizeSaves + 1, saves);
                var resizedSize = Box("").Bounds.Size;
                var edge = Assert.Single(canvas.Children.OfType<Avalonia.Controls.Shapes.Path>());
                var outputPoint = new Point(30 + resizedSize.Width + 0.1, 108);
                Assert.True(edge.Data.StrokeContains(new Avalonia.Media.Pen(Avalonia.Media.Brushes.LightSkyBlue, 2), outputPoint));
                Assert.True(history.Undo());
                Assert.Null(root.EventGraph.GetNode("").Width);
                window.UpdateLayout();
                Assert.Equal(originalSize, Box("").Bounds.Size);
                Assert.True(history.Redo());
                window.UpdateLayout();
                Assert.Equal(resizedSize, Box("").Bounds.Size);
                Resize("", new Vector(-2000, -2000));
                Assert.Equal(Box("").MinWidth, Box("").Width);
                Assert.Equal(Box("").MinHeight, Box("").Height);
                var lastPort = Box("").GetVisualDescendants().OfType<TextBlock>().Last(block => block.Tag is string);
                var resizeGrip = Box("").GetVisualDescendants().OfType<Border>().Single(border => Equals(border.Tag, "Resize node"));
                Assert.True(lastPort.TranslatePoint(new Point(0, lastPort.Bounds.Height), Box("")).Value.Y <=
                    resizeGrip.TranslatePoint(new Point(0, 0), Box("")).Value.Y);
                Assert.True(history.Undo());
                window.UpdateLayout();
                var beforeCancelSaves = saves;
                Resize("", new Vector(30, 40), cancel: true);
                Assert.Equal(resizedSize, Box("").Bounds.Size);
                Assert.Equal(beforeCancelSaves, saves);
                Resize("child", new Vector(30 * resizeZoom, 20 * resizeZoom));
                Assert.Equal(originalChildSize.Width + 30, root.EventGraph.GetNode("child").Width.Value, 8);
                Assert.Equal(originalChildSize.Height + 20, root.EventGraph.GetNode("child").Height.Value, 8);
                Assert.Single(root.EventGraph.Connections);
                var header = WindowPoint(new Point(100, 45));
                var moved = header + new Vector(50, 80);
                window.MouseDown(header, MouseButton.Left, RawInputModifiers.None);
                window.MouseMove(moved, RawInputModifiers.LeftMouseButton);
                window.MouseUp(moved, MouseButton.Left, RawInputModifiers.None);
                var zoom = canvas.RenderTransform.Value.M11;
                Assert.Equal(30 + 50 / zoom, root.EventGraph.GetNode("").X.Value, 8);
                Assert.Equal(30 + 80 / zoom, root.EventGraph.GetNode("").Y.Value, 8);
                Assert.True(history.Undo());
                Assert.Equal(30, root.EventGraph.GetNode("").X);
                if (navigateCamera)
                {
                    window.UpdateLayout();
                    var negativeDragStart = WindowPoint(new Point(100, 45));
                    var negativeDragEnd = negativeDragStart + new Vector(-120 * zoom, -90 * zoom);
                    window.MouseDown(negativeDragStart, MouseButton.Left, RawInputModifiers.None);
                    window.MouseMove(negativeDragEnd, RawInputModifiers.LeftMouseButton);
                    window.MouseUp(negativeDragEnd, MouseButton.Left, RawInputModifiers.None);
                    Assert.Equal(-90, root.EventGraph.GetNode("").X.Value, 8);
                    Assert.Equal(-60, root.EventGraph.GetNode("").Y.Value, 8);
                    Assert.True(history.Undo());
                    Assert.Equal(30, root.EventGraph.GetNode("").X);
                    Assert.True(history.Redo());
                    Assert.Equal(-90, root.EventGraph.GetNode("").X.Value, 8);
                    Assert.Equal(zoom, canvas.RenderTransform.Value.M11);
                    window.UpdateLayout();
                    var negativeHeader = WindowPoint(new Point(-20, -45));
                    var movedNegativeHeader = negativeHeader + new Vector(30 * zoom, 20 * zoom);
                    window.MouseDown(negativeHeader, MouseButton.Left, RawInputModifiers.None);
                    window.MouseMove(movedNegativeHeader, RawInputModifiers.LeftMouseButton);
                    window.MouseUp(movedNegativeHeader, MouseButton.Left, RawInputModifiers.None);
                    Assert.Equal(-60, root.EventGraph.GetNode("").X.Value, 8);
                    Assert.Equal(-40, root.EventGraph.GetNode("").Y.Value, 8);
                    Assert.True(history.Undo());
                    Assert.Equal(-90, root.EventGraph.GetNode("").X.Value, 8);
                    Assert.True(history.Undo());
                }
                Assert.DoesNotContain(panel.GetVisualDescendants().OfType<Button>(),
                    button => button.Content is string label && label.StartsWith("Add ", StringComparison.Ordinal));
                Assert.Null(panel.FindControl<TextBox>("SiblingID"));
                Assert.Equal(4, canvas.Children.OfType<Border>().Count());
                Assert.Contains("GameStarted", Ports(EventGraph.GlobalKey));
                Assert.Contains("GlobalPulse", Ports(EventGraph.GlobalKey));
                Assert.DoesNotContain("Pulse", Ports(EventGraph.GlobalKey));
                Assert.Null(Box(EventGraph.GlobalKey).ContextMenu);
                Assert.Null(Header(EventGraph.GlobalKey).ContextMenu);
                foreach (var key in new[] { EventGraph.GlobalKey })
                {
                    Assert.NotEqual(TitleColor(""), TitleColor(key));
                    Assert.NotEqual(TitleColor("child"), TitleColor(key));
                    Assert.Equal(TitleColor(EventGraph.GlobalKey), TitleColor(key));
                    window.UpdateLayout();
                    var size = Box(key).Bounds.Size;
                    Resize(key, new Vector(20 * resizeZoom, 16 * resizeZoom));
                    Assert.Equal(size.Width + 20, root.EventGraph.GetNode(key).Width.Value, 8);
                    Assert.Equal(size.Height + 16, root.EventGraph.GetNode(key).Height.Value, 8);
                }
                foreach (var inherited in new[] { CoreComponent.DrawableComponent(), CoreComponent.EntityDataComponent() })
                {
                    var leaf = new Component { ClassName = "Leaf" + inherited.ClassName, BaseInheritedComponent = inherited };
                    WithID(leaf, leaf.ClassName);
                    root.Children.Add(leaf);
                    typeof(Component).GetProperty(nameof(Component.ParentComponent)).SetValue(leaf, root);
                    hooks.Shoot(new ComponentAddedHook { Parent = root, Child = leaf });
                    Assert.Empty(Ports(leaf.ID));
                }
                void CheckMenu(Control source, Component component = null)
                {
                    expectedMenuComponent = component;
                    window.UpdateLayout();
                    var menu = source.ContextMenu;
                    Assert.NotNull(menu);
                    Size? firstSize = null;
                    for (var opening = 0; opening < 3; opening++)
                    {
                        var point = source.TranslatePoint(new Point(10, 10), window).Value;
                        window.MouseMove(point, RawInputModifiers.None);
                        window.MouseDown(point, MouseButton.Right, RawInputModifiers.None);
                        window.MouseUp(point, MouseButton.Right, RawInputModifiers.None);
                        Assert.True(menu.IsOpen);
                        try
                        {
                            var host = TopLevel.GetTopLevel(menu);
                            Assert.NotNull(host);
                            host.UpdateLayout();
                            Assert.Equal(PlacementMode.AnchorAndGravity, menu.Placement);
                            Assert.NotNull(menu.PlacementRect);
                            var item = Assert.IsType<MenuItem>(Assert.Single(menu.Items));
                            Assert.True(item.Bounds.Width > 0 && item.Bounds.Height > 0);
                            var position = item.TranslatePoint(new Point(0, 0), menu).Value;
                            Assert.True(position.X >= 0 && position.Y >= 0);
                            Assert.True(position.X + item.Bounds.Width <= menu.Bounds.Width);
                            Assert.True(position.Y + item.Bounds.Height <= menu.Bounds.Height);
                            Assert.InRange(menu.Bounds.Height - item.Bounds.Height, 0, 30);
                            if (firstSize.HasValue) Assert.Equal(firstSize.Value, menu.Bounds.Size);
                            else firstSize = menu.Bounds.Size;
                            if (component != null)
                            {
                                Assert.InRange(menu.PlacementRect.Value.X, 9.999999, 10.000001);
                                Assert.InRange(menu.PlacementRect.Value.Y, 9.999999, 10.000001);
                                Assert.Equal("Explorer action", item.Header);
                                Assert.True(selection.IsComponentExplorerActive);
                                Assert.Same(component, selection.SelectedNode);
                                item.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
                            }
                        }
                        finally { menu.Close(); }
                    }
                }
                CheckMenu(Box("child").GetVisualDescendants().OfType<TextBlock>()
                    .First(port => port.Tag is string));
                CheckMenu(Header(""), root);
                Assert.Equal(new[] { root, child }, selection.SelectedNodes);
                CheckMenu(Header("child"), child);
                Assert.Equal(new[] { root, child }, selection.SelectedNodes);
                CheckMenu(Header("child/nested"), nested);
                Assert.Same(nested, Assert.Single(selection.SelectedNodes));
                Assert.Equal(9, clipboardReads);
                Assert.Equal(9, menuRequests);
                Assert.Equal(9, menuClicks);
                Assert.Null(Box("child").ContextMenu);
                Assert.Empty(Header(EventGraph.GlobalKey).GetVisualDescendants().OfType<Image>());
                window.UpdateLayout();
                TextBlock Input(string key, string name) => Box(key).GetVisualDescendants().OfType<TextBlock>()
                    .Single(port => port.Tag is EventInputDefinition input && input.Name == name);
                Assert.Equal(new[] { "Hide", "Pause", "Show", "Unpause" }, Box("").GetVisualDescendants().OfType<TextBlock>()
                    .Select(port => port.Tag).OfType<EventInputDefinition>().Select(input => input.Name));
                void ConnectInput(string target, string name, string source = "child", string signal = "Pulse")
                {
                    window.UpdateLayout();
                    var port = Box(source).GetVisualDescendants().OfType<TextBlock>().Single(port => Equals(port.Tag, signal));
                    var sourcePoint = port.TranslatePoint(new Point(port.Bounds.Width - 6, 14), window).Value;
                    var targetPort = Input(target, name);
                    var targetPoint = targetPort.TranslatePoint(new Point(targetPort.Bounds.Width - 6, 14), window).Value;
                    window.MouseMove(sourcePoint, RawInputModifiers.None);
                    window.MouseDown(sourcePoint, MouseButton.Left, RawInputModifiers.None);
                    window.MouseMove(targetPoint, RawInputModifiers.LeftMouseButton);
                    window.MouseUp(targetPoint, MouseButton.Left, RawInputModifiers.None);
                }
                var beforeInputs = root.EventGraph.Connections.Count;
                var retainedHandlers = root.EventGraph.Handlers.Count;
                ConnectInput("", "Hide");
                ConnectInput("", "Show");
                Assert.Equal(new[] { "Hide", "Show" }, root.EventGraph.Connections.Where(edge => edge.Input != null).Select(edge => edge.Input));
                Assert.Equal(retainedHandlers, root.EventGraph.Handlers.Count);
                Assert.True(history.Undo());
                Assert.True(history.Undo());
                Assert.Equal(beforeInputs, root.EventGraph.Connections.Count);
                Assert.True(history.Redo());
                Assert.Equal("Hide", Assert.Single(root.EventGraph.Connections, edge => edge.Input != null).Input);
                Toggle("");
                Assert.Equal("Hide", Assert.Single(Box("").GetVisualDescendants().OfType<TextBlock>()
                    .Select(port => port.Tag).OfType<EventInputDefinition>()).Name);
                Toggle("");
                Assert.True(history.Undo());
                Assert.True(history.Undo());
                CheckMenu(Input("", "Hide"));
                Input("", "Hide").ContextMenu.Items.OfType<MenuItem>().Single()
                    .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
                Assert.DoesNotContain(root.EventGraph.Connections, edge => edge.Input != null);
                Assert.True(history.Undo());
                Assert.True(history.Undo());
                var beforeReject = saves;
                ConnectInput("child", "WrongPayload");
                Assert.Equal(beforeInputs, root.EventGraph.Connections.Count);
                Assert.Equal(beforeReject, saves);
                Assert.Contains("does not accept", panel.FindControl<TextBlock>("ValidationMessage").Text);
                ConnectInput("child", "Pause", EventGraph.GlobalKey, "GlobalPulse");
                var globalConnection = Assert.Single(root.EventGraph.Connections, edge => edge.Source == EventGraph.GlobalKey);
                Assert.Equal("Pause", globalConnection.Input);
                Assert.True(history.Undo());
                Assert.DoesNotContain(root.EventGraph.Connections, edge => edge.Source == EventGraph.GlobalKey);
                Assert.NotNull(Box(EventGraph.GlobalKey));
                Assert.True(history.Redo());
                Assert.Contains(root.EventGraph.Connections, edge => edge.Source == EventGraph.GlobalKey);
                Assert.True(history.Undo());
                window.UpdateLayout();
                hooks.Shoot(new ComponentFocusHook
                {
                    Project = project, Component = child, Root = false, Selection = new[] { root, child }
                });
                try
                {
                    using var command = (IDisposable)Activator.CreateInstance(typeof(CoreComponent).Assembly
                        .GetType("TypeDCore.Commands.AddNodeCommand", true), new object[] { resources });
                    var definition = Definition("Dropped");
                    TypeD.Models.ViewerDragPayload.SetComponent(definition);
                    DragEventArgs Drag(Avalonia.Interactivity.RoutedEvent<DragEventArgs> routedEvent, Point point)
                    {
                        var transfer = new DataTransfer();
                        transfer.Add(DataTransferItem.CreateText(definition.FullName));
                        var drag = new DragEventArgs(routedEvent, transfer, viewport,
                            canvas.TranslatePoint(point, viewport).Value, KeyModifiers.None);
                        viewport.RaiseEvent(drag);
                        return drag;
                    }
                    var leaf = root.Children.Last();
                    var leafBox = Box(leaf.ID);
                    var leafPoint = new Point(Canvas.GetLeft(leafBox) + 10, Canvas.GetTop(leafBox) + 10);
                    Assert.Equal(DragDropEffects.None, Drag(DragDrop.DragOverEvent, leafPoint).DragEffects);
                    var childCount = child.Children.Count;
                    var rootCount = root.Children.Count;
                    Assert.Equal(DragDropEffects.Copy, Drag(DragDrop.DragOverEvent, new Point(390, 40)).DragEffects);
                    Assert.Equal(DragDropEffects.Copy, Drag(DragDrop.DropEvent, new Point(390, 40)).DragEffects);
                    Assert.Equal(rootCount, root.Children.Count);
                    var added = child.Children.Last();
                    Assert.Equal("Dropped", added.ClassName);
                    Assert.Equal(childCount + 1, child.Children.Count);
                    Assert.Same(child, added.ParentComponent);
                    Assert.True(history.Undo());
                    Assert.Equal(childCount, child.Children.Count);
                    Assert.True(history.Redo());
                    Assert.Same(added, child.Children.Last());
                    Assert.True(history.Undo());
                    window.UpdateLayout();
                    var background = new Point(800, 200);
                    Assert.Equal(DragDropEffects.Copy, Drag(DragDrop.DropEvent, background).DragEffects);
                    Assert.Equal(rootCount + 1, root.Children.Count);
                    Assert.True(history.Undo());
                }
                finally
                {
                    TypeD.Models.ViewerDragPayload.Clear();
                }
                window.UpdateLayout();
                var staleHeader = Header("child");
                var pendingClipboard = new TaskCompletionSource();
                clipboardRead = pendingClipboard.Task;
                var menuPoint = staleHeader.TranslatePoint(new Point(10, 10), window).Value;
                window.MouseMove(menuPoint, RawInputModifiers.None);
                window.MouseDown(menuPoint, MouseButton.Right, RawInputModifiers.None);
                window.MouseUp(menuPoint, MouseButton.Right, RawInputModifiers.None);
                Assert.False(staleHeader.ContextMenu.IsOpen);
                Assert.Equal(10, clipboardReads);
                hooks.Shoot(new ComponentFocusHook { Project = project, Component = nested, Root = false });
                pendingClipboard.SetResult();
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                Assert.False(staleHeader.ContextMenu.IsOpen);
                Assert.Equal(9, menuRequests);
                pendingClipboard = new TaskCompletionSource();
                clipboardRead = pendingClipboard.Task;
                window.MouseDown(menuPoint, MouseButton.Right, RawInputModifiers.None);
                window.MouseUp(menuPoint, MouseButton.Right, RawInputModifiers.None);
                Assert.Equal(11, clipboardReads);
                hooks.Shoot(new ComponentIconChangedHook { Project = project, Component = child });
                pendingClipboard.SetResult();
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                Assert.False(staleHeader.ContextMenu.IsOpen);
                Assert.Equal(9, menuRequests);
                root.ReadOnly = true;
                hooks.Shoot(new ComponentIconChangedHook { Project = project, Component = root });
                Assert.True(canvas.IsEnabled);
                CheckMenu(Header(""), root);
                Assert.False(Header("").GetVisualDescendants().OfType<Button>().Single().IsEnabled);
                Assert.False(Box("").GetVisualDescendants().OfType<Border>()
                    .Single(border => Equals(border.Tag, "Resize node")).IsEnabled);
                Assert.Null(Box(EventGraph.GlobalKey).ContextMenu);
                panel.Dispose();
                hooks.Shoot(new CloseComponentHook { Project = project, Component = root });
                Assert.Equal(6, canvas.Children.OfType<Border>().Count());
            }
            finally
            {
                window.Close();
                resourceProperty.SetValue(null, previousResources);
            }
        });
    }

    [Fact]
    public void NamedConnectionsRejectMissingIncompatibleAndAmbiguousInputs()
    {
        var owner = Definition("Inputs", runtimeBase: typeof(SignalGraphEntity));
        var connection = new EventConnection
        {
            Signal = "Pulse", EventType = typeof(EventSystemTests.Ping).FullName, Input = "WrongPayload"
        };
        owner.EventGraph.Connections.Add(connection);
        Assert.Contains("does not accept", Assert.Throws<InvalidOperationException>(() => new TestCode(owner).Output()).Message);
        connection.Input = "Missing";
        Assert.Contains("not exposed", Assert.Throws<InvalidOperationException>(() => new TestCode(owner).Output()).Message);
        var unbuilt = Definition("Unbuilt", runtimeBase: typeof(AmbiguousInputEntity));
        unbuilt.Interfaces.Add(typeof(TypeOEngine.Typedeaf.Core.Entities.Interfaces.IDrawable));
        unbuilt.EventGraph.Connections.Add(new EventConnection
        {
            Signal = "Pulse", EventType = typeof(EventSystemTests.Ping).FullName, Input = "Hide"
        });
        Assert.Contains("conflicting declarations", Assert.Throws<InvalidOperationException>(() => new TestCode(unbuilt).Output()).Message);
    }

    [Fact]
    public async Task LoadedPublicSignalsAndPermanentGlobalNodeRefreshAnOpenedChild()
    {
        await AvaloniaTestSession.Run(() =>
        {
            var project = ComponentCreationTests.MakeProject();
            typeof(Project).GetProperty(nameof(Project.Assembly)).SetValue(project, typeof(SignalGraphEntity).Assembly);
            var root = Definition(nameof(SignalGraphEntity));
            root.Namespace = typeof(SignalGraphEntity).Namespace;
            root.Interfaces.Add(typeof(TypeOEngine.Typedeaf.Core.Entities.Interfaces.IDrawable));
            var parent = Definition("Parent", scene: true, runtimeBase: typeof(SignalGraphScene));
            var sibling = Definition("Sibling", runtimeBase: typeof(SignalGraphEntity));
            parent.Children.AddRange(new[] { root, sibling });
            typeof(Component).GetProperty(nameof(Component.ParentComponent)).SetValue(root, parent);
            var hooks = (IHookModel)Activator.CreateInstance(typeof(Component).Assembly.GetType("TypeD.Models.HookModel", true));
            var history = (ICommandHistoryModel)Activator.CreateInstance(typeof(Component).Assembly.GetType("TypeD.Models.CommandHistoryModel", true));
            var selection = Proxy<INodeSelectionModel>((method, _) => method.Name switch
            {
                "get_Project" => project, "get_OpenedComponent" => root, _ => null
            });
            var resources = Proxy<IResourceModel>((method, _) =>
            {
                var service = method.GetGenericArguments()[0];
                if (service == typeof(IHookModel)) return hooks;
                if (service == typeof(ICommandHistoryModel)) return history;
                if (service == typeof(INodeSelectionModel)) return selection;
                if (service == typeof(IIconModel)) return Proxy<IIconModel>((_, _) => null);
                if (service == typeof(IComponentProvider)) return Proxy<IComponentProvider>((_, _) => null);
                if (service == typeof(IProjectModel)) return Proxy<IProjectModel>((_, _) => null);
                if (service == typeof(ILogModel)) return Proxy<ILogModel>((_, _) => null);
                throw new InvalidOperationException(service.Name);
            });
            using var panel = new EventsPanel(project, resources);
            var window = new Window { Width = 1300, Height = 800, Content = panel };
            window.Show();
            window.UpdateLayout();
            try
            {
                var canvas = panel.FindControl<Canvas>("GraphCanvas");
                Border Box(string key) => canvas.Children.OfType<Border>().Single(box => Equals(box.Tag, key));
                List<string> Ports(string key) => Box(key).GetVisualDescendants().OfType<TextBlock>()
                    .Select(block => block.Tag).OfType<string>().ToList();
                Assert.Contains("OtherPulse", Ports(""));
                Assert.DoesNotContain("Unexposed", Ports(""));
                var inputs = Box("").GetVisualDescendants().OfType<TextBlock>().Select(port => port.Tag)
                    .OfType<EventInputDefinition>().Select(input => input.Name).ToList();
                Assert.Contains("Hide", inputs);
                Assert.Contains("Show", inputs);
                Assert.Contains("Pause", inputs);
                Assert.Contains("Unpause", inputs);
                Assert.Equal(2, canvas.Children.OfType<Border>().Count());
                Assert.True(root.EventGraph.IsEmpty);
                Assert.Contains("GlobalPulse", Ports(EventGraph.GlobalKey));
                Assert.DoesNotContain("OtherPulse", Ports(EventGraph.GlobalKey));
                Assert.Null(Box(EventGraph.GlobalKey).ContextMenu);
                Box("").GetVisualDescendants().OfType<Button>().Single()
                    .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                Assert.Empty(Ports(""));
                Assert.True(history.Undo());
                Assert.Contains("OtherPulse", Ports(""));
                var globalPorts = Ports(EventGraph.GlobalKey);
                Box(EventGraph.GlobalKey).GetVisualDescendants().OfType<Button>().Single()
                    .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                Assert.Empty(Ports(EventGraph.GlobalKey));
                Assert.NotNull(Box(EventGraph.GlobalKey));
                Assert.True(history.Undo());
                Assert.Equal(globalPorts, Ports(EventGraph.GlobalKey));
                Assert.True(root.EventGraph.IsEmpty);
                var other = Definition("Other");
                hooks.Shoot(new OpenComponentHook { Project = project, Component = other });
                Assert.Equal(2, canvas.Children.OfType<Border>().Count());
                Assert.Equal(globalPorts, Ports(EventGraph.GlobalKey));
                Assert.True(other.EventGraph.IsEmpty);
                Assert.Null(Box(EventGraph.GlobalKey).ContextMenu);
            }
            finally { window.Close(); }
        });
    }

    [Fact]
    public void LegacyConnectionsMigrateOnlyWhenOnePublicSignalMatches()
    {
        var owner = Definition("Legacy", runtimeBase: typeof(SignalGraphEntity));
        var connection = new EventConnection
        {
            EventType = typeof(ChildAddedEvent).FullName, Handler = "OnChildAdded"
        };
        owner.EventGraph.Connections.Add(connection);
        var (_, generated) = new TestCode(owner).Output();
        Assert.Equal("ChildAdded", connection.Signal);
        Assert.Contains("GetSignal<global::TypeOEngine.Typedeaf.Core.Engine.Events.ChildAddedEvent>(\"ChildAdded\")", generated);
        connection.Signal = null;
        connection.EventType = typeof(EventSystemTests.Ping).FullName;
        var ambiguous = Assert.Throws<InvalidOperationException>(() => new TestCode(owner).Output());
        Assert.Contains("matches 3 exposed signals", ambiguous.Message);
        Assert.Null(connection.Signal);
        connection.Signal = "OtherPulse";
        Assert.Contains("\"OtherPulse\"", new TestCode(owner).Output().Generated);
        connection.Signal = "Unexposed";
        Assert.Throws<InvalidOperationException>(() => new TestCode(owner).Output());
        connection.Signal = null;
        connection.EventType = typeof(EventSystemTests.SpecialPing).FullName;
        Assert.Contains("matches 0 exposed signals", Assert.Throws<InvalidOperationException>(() => new TestCode(owner).Output()).Message);
    }

    private static Component Definition(string name, bool scene = false, Type runtimeBase = null)
    {
        var inherited = scene ? CoreComponent.SceneComponent() : CoreComponent.EntityComponent();
        if (runtimeBase != null)
            inherited = new Component
            {
                ClassName = runtimeBase.Name, Namespace = runtimeBase.Namespace,
                BaseInheritedComponent = inherited
            };
        var component = new Component
        {
            ClassName = name, Namespace = "GraphGame",
            BaseInheritedComponent = inherited,
            Template = scene ? new SceneComponentTemplate() : new EntityComponentTemplate()
        };
        typeof(TypeD.Components.ComponentTemplate).GetProperty("Component").SetValue(component.Template, component);
        component.Template.Init();
        return component;
    }

    private static void WithID(Component component, string id)
        => component.Properties.Add(new Property { Name = "ID", Type = typeof(string), Value = id, ReadOnly = true });

    private sealed class TestCode(Component component) : EntityCode(component)
    {
        public (string User, string Generated) Output()
        {
            Writer.TargetFile = TypeDFile;
            InitTypeDClass();
            Writer.TargetFile = BaseFile;
            InitClass();
            Generate();
            return (BaseFile.Output.ToString(), TypeDFile.Output.ToString());
        }
    }

    private sealed class TestSceneCode(Component component) : SceneCode(component)
    {
        public (string User, string Generated) Output()
        {
            Writer.TargetFile = TypeDFile;
            InitTypeDClass();
            Writer.TargetFile = BaseFile;
            InitClass();
            Generate();
            return (BaseFile.Output.ToString(), TypeDFile.Output.ToString());
        }
    }

    private static T Proxy<T>(Func<MethodInfo, object[], object> callback) where T : class
    {
        var proxy = DispatchProxy.Create<T, ComponentCreationTests.CallbackProxy>();
        ((ComponentCreationTests.CallbackProxy)(object)proxy).Callback = callback;
        return proxy;
    }
}

public class SignalGraphEntity : Entity, IUpdatable
{
    protected virtual void InternalInitialize() { }
    public bool Pause { get; set; }
    public void Update(double dt) { }
    public int InputCalls { get; private set; }

    [TypeOEventHandler]
    public void Receive(EventSystemTests.Ping evt) => InputCalls++;

    [TypeOEventHandler]
    public void WrongPayload(GameExitingEvent evt) { }

    [TypeOEvent]
    public EventSignal<GenericGraphEvent<int>> GenericPulse { get; private set; }

    [TypeOEvent]
    public EventSignal<EventSystemTests.Ping> Pulse { get; private set; }

    [TypeOEvent]
    public EventSignal<EventSystemTests.Ping> OtherPulse { get; private set; }

    [TypeOEvent(Global = true)]
    public EventSignal<EventSystemTests.Ping> GlobalPulse { get; private set; }

    public EventSignal<EventSystemTests.Ping> Unexposed { get; } = new();

    [TypeOEvent]
    protected EventSignal<EventSystemTests.Ping> PrivatePulse { get; } = new();
}

public class SignalGraphScene : EventSystemTests.EventScene
{
    [TypeOEvent]
    public EventSignal<EventSystemTests.Ping> Pulse { get; private set; }
}

public class SignalGraphData : EntityData
{
    public int Calls { get; private set; }
    protected override void Initialize() { }
    [TypeOEventHandler]
    public void Receive() => Calls++;
}

public class SignalGraphDrawable : TypeOEngine.Typedeaf.Core.Entities.Drawables.Drawable
{
    protected override void Initialize() { }
    protected override void Cleanup() { }
    public override void Draw(TypeOEngine.Typedeaf.Core.Engine.Graphics.Interfaces.ICanvas canvas) { }
}

public class AmbiguousInputEntity : SignalGraphEntity
{
    [TypeOEventHandler("Hide")]
    public void WrongHide(EventSystemTests.Ping evt) { }
}

public class GenericGraphEvent<T> : TypeOEvent { }
