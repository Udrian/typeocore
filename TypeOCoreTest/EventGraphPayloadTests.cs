using System.Reflection;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using TypeD.Models.Data;
using TypeD.Models.Data.Hooks;
using TypeD.Models.Data.PropertyDefinitions;
using TypeD.Models.Interfaces;
using TypeD.Models.Providers.Interfaces;
using TypeD.ViewModel;
using TypeDCore.Code.Entity;
using TypeDCore.Components;
using TypeDCore.Models.Data.Hooks;
using TypeDCore.View.Panels;
using TypeOEngine.Typedeaf.Core.Attributes;
using TypeOEngine.Typedeaf.Core.Engine;
using TypeOEngine.Typedeaf.Core.Engine.Events;
using TypeOEngine.Typedeaf.Core.Entities;

namespace TypeOCoreTest;

[Collection("EditorStaticResources")]
public class EventGraphPayloadTests
{
    [Fact]
    public void GeneratedPayloads_UseGraphValuesAndDefaultsIndependentlyOfTriggerValues()
    {
        var root = Definition();
        root.EventGraph.Connections.Add(new EventConnection
        {
            Signal = "Typed", EventType = typeof(GraphPayloadEvent).FullName, Input = "Receive",
            PayloadValues = new()
            {
                ["StartFrame"] = JsonSerializer.SerializeToElement(12),
                ["Layers"] = JsonSerializer.SerializeToElement(new[] { "Run", "Jump" })
            }
        });
        root.EventGraph.Connections.Add(new EventConnection
        {
            Signal = "Typed", EventType = typeof(GraphPayloadEvent).FullName, Input = "Forward"
        });
        root.EventGraph.Connections.Add(new EventConnection
        {
            Signal = "Typed", EventType = typeof(GraphPayloadEvent).FullName, Input = "ReceiveDefaults"
        });
        root.EventGraph.Connections.Add(new EventConnection
        {
            Source = EventGraph.GlobalKey, Signal = "GameStarted", EventType = typeof(GameStartedEvent).FullName, Input = "Receive"
        });
        var copy = new EventGraph(root.EventGraph);
        root.EventGraph.Connections[0].PayloadValues["StartFrame"] = JsonSerializer.SerializeToElement(99);
        root.EventGraph = JsonSerializer.Deserialize<EventGraph>(JsonSerializer.Serialize(copy));
        var properties = Properties();
        var resources = Proxy<IResourceModel>((_, _) => properties);
        var previous = ViewModelBase.ResourceModel;
        typeof(ViewModelBase).GetProperty(nameof(ViewModelBase.ResourceModel)).SetValue(null, resources);
        try
        {
            var (user, generated) = new TestCode(root).Output();
            var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES"))
                .Split(Path.PathSeparator).Select(path => MetadataReference.CreateFromFile(path))
                .Append(MetadataReference.CreateFromFile(typeof(Entity).Assembly.Location))
                .Append(MetadataReference.CreateFromFile(typeof(GraphPayloadEvent).Assembly.Location));
            var compilation = CSharpCompilation.Create("PayloadGraph" + Guid.NewGuid().ToString("N"),
                new[] { user, generated }.Select(text => CSharpSyntaxTree.ParseText(text)), references,
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
            using var output = new MemoryStream();
            var result = compilation.Emit(output);
            Assert.True(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
            var type = Assembly.Load(output.ToArray()).GetType(root.FullName, true);
            var engine = (TypeO)TypeO.Create<EventSystemTests.EventGame>("Graph payloads");
            engine.Start();
            try
            {
                var scene = ((EventSystemTests.EventGame)engine.Context.Game).Scene;
                var receiver = (GraphPayloadReceiver)scene.Entities.Create(type, "receiver");
                var original = new GraphPayloadEvent { StartFrame = 4, Loop = true, Note = "incoming", Layers = new() { "original" } };
                receiver.Typed.Emit(original);
                var received = Assert.Single(receiver.Received);
                Assert.NotSame(original, received);
                Assert.Equal(12, received.StartFrame);
                Assert.False(received.Loop);
                Assert.Equal("constructor", received.Note);
                Assert.Equal(new[] { "Run", "Jump" }, received.Layers);
                Assert.Equal(4, original.StartFrame);
                Assert.Equal(new[] { "original" }, original.Layers);
                Assert.Same(original, Assert.Single(receiver.Forwarded));
                var defaults = Assert.Single(receiver.Defaulted);
                Assert.NotSame(original, defaults);
                Assert.Equal(3, defaults.StartFrame);
                Assert.False(defaults.Loop);
                Assert.Equal(new[] { "default" }, defaults.Layers);
                Assert.Same(receiver, received.Sender);
                Assert.False(received.IsGlobal);
                received.Layers.Clear();
                receiver.Typed.Emit(original);
                Assert.Equal(new[] { "Run", "Jump" }, receiver.Received[1].Layers);
                engine.Context.Game.GameStarted.Emit(new GameStartedEvent());
                var adapted = receiver.Received.Last();
                Assert.Equal(3, adapted.StartFrame);
                Assert.False(adapted.Loop);
                Assert.Equal(new[] { "default" }, adapted.Layers);
                Assert.Same(engine.Context.Game, adapted.Sender);
                Assert.True(adapted.IsGlobal);
            }
            finally { engine.Context.Exit(); }
        }
        finally
        {
            typeof(ViewModelBase).GetProperty(nameof(ViewModelBase.ResourceModel)).SetValue(null, previous);
        }
    }

    [Theory]
    [InlineData("Note", "\"unmarked\"", true, "not an editable TypeOProperty")]
    [InlineData("StartFrame", "\"not an integer\"", true, "Invalid payload value")]
    [InlineData("Missing", "1", true, "not an editable TypeOProperty")]
    [InlineData("Layers", "[\"Run\"]", false, "Register a property definition")]
    public void InvalidPayloadValues_AreRejectedBeforeGeneratingCode(string name, string json, bool registerDefinitions, string error)
    {
        var root = Definition();
        using var document = JsonDocument.Parse(json);
        root.EventGraph.Connections.Add(new EventConnection
        {
            Signal = "Trigger", EventType = typeof(TypeOEvent).FullName, Input = "Receive",
            PayloadValues = new() { [name] = document.RootElement.Clone() }
        });
        var properties = registerDefinitions ? Properties() : Proxy<IPropertyModel>((_, _) => null);
        var resources = Proxy<IResourceModel>((_, _) => properties);
        var previous = ViewModelBase.ResourceModel;
        typeof(ViewModelBase).GetProperty(nameof(ViewModelBase.ResourceModel)).SetValue(null, resources);
        try
        {
            var exception = Assert.Throws<InvalidOperationException>(() => new TestCode(root).Output());
            Assert.Contains(error, exception.Message);
        }
        finally
        {
            typeof(ViewModelBase).GetProperty(nameof(ViewModelBase.ResourceModel)).SetValue(null, previous);
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task PayloadConnectors_EditPerConnectionSupportUndoAndRespectReadOnly(bool usePicker, bool useLabels)
    {
        await AvaloniaTestSession.Run(() =>
        {
            var labels = new[] { "Run", "Jump", "Disabled", "default" }
                .ToDictionary(value => value, value => value + " state", StringComparer.Ordinal);
            string Label(string value) => useLabels ? labels.GetValueOrDefault(value, value) : value;
            Application.Current.Styles.Add(new Avalonia.Themes.Fluent.FluentTheme());
            var project = ComponentCreationTests.MakeProject();
            var root = Definition();
            root.EventGraph.Connections.Add(new EventConnection
            {
                Signal = "Trigger", EventType = typeof(TypeOEvent).FullName, Input = "Receive"
            });
            root.EventGraph.Connections.Add(new EventConnection
            {
                Signal = "Typed", EventType = typeof(GraphPayloadEvent).FullName, Input = "Receive"
            });
            var properties = Properties();
            properties.Register(new InlineIntDefinition());
            properties.Register(new InlineBoolDefinition());
            var assembly = typeof(Component).Assembly;
            var hooks = (IHookModel)Activator.CreateInstance(assembly.GetType("TypeD.Models.HookModel", true));
            if (usePicker)
                hooks.AddHook<EventGraphPayloadPropertyHook>(hook =>
                {
                    Assert.Same(project, hook.Project);
                    Assert.Same(root, hook.Target);
                    Assert.Equal(typeof(GraphPayloadEvent), hook.EventType);
                    if (hook.Property.Name == "Layers")
                    {
                        hook.Property.DynamicOptions = _ => new[] { "Run", "Jump", "Disabled", "Run" };
                        if (useLabels) hook.Property.DynamicOptionLabel = (_, value) => Label(value);
                    }
                });
            var history = (ICommandHistoryModel)Activator.CreateInstance(assembly.GetType("TypeD.Models.CommandHistoryModel", true));
            var saved = "";
            var errors = new List<string>();
            var selection = Proxy<INodeSelectionModel>((method, _) => method.Name switch
            {
                "get_Project" => project, "get_OpenedComponent" => root, _ => null
            });
            var resources = Proxy<IResourceModel>((method, _) =>
            {
                var service = method.GetGenericArguments()[0];
                if (service == typeof(IHookModel)) return hooks;
                if (service == typeof(INodeSelectionModel)) return selection;
                if (service == typeof(ICommandHistoryModel)) return history;
                if (service == typeof(IPropertyModel)) return properties;
                if (service == typeof(IIconModel)) return Proxy<IIconModel>((_, _) => null);
                if (service == typeof(IComponentProvider)) return Proxy<IComponentProvider>((method, _) =>
                {
                    if (method.Name == "Save") saved = JsonSerializer.Serialize(root.EventGraph);
                    return null;
                });
                if (service == typeof(IProjectModel)) return Proxy<IProjectModel>((_, _) => null);
                if (service == typeof(ILogModel)) return Proxy<ILogModel>((_, args) => { errors.Add(args[0]?.ToString()); return null; });
                throw new InvalidOperationException(service.Name);
            });
            var previous = ViewModelBase.ResourceModel;
            typeof(ViewModelBase).GetProperty(nameof(ViewModelBase.ResourceModel)).SetValue(null, resources);
            using var panel = new GraphPanel(project, resources);
            var window = new Window { Width = 1100, Height = 750, Content = panel };
            window.Show();
            void Layout() { Dispatcher.UIThread.RunJobs(); window.UpdateLayout(); }
            var canvas = panel.FindControl<Canvas>("GraphCanvas");
            Flyout Open(int index)
            {
                Layout();
                var connector = panel.GetVisualDescendants().OfType<Button>().Single(button =>
                    button.Name == "InputPayloadConnector" && ReferenceEquals(button.Tag, root.EventGraph.Connections[index]));
                var point = connector.TranslatePoint(new Point(connector.Bounds.Width / 2, connector.Bounds.Height / 2), window).Value;
                window.MouseMove(point, RawInputModifiers.None);
                window.MouseDown(point, MouseButton.Left, RawInputModifiers.None);
                window.MouseUp(point, MouseButton.Left, RawInputModifiers.None);
                Layout();
                var flyout = Assert.IsType<Flyout>(FlyoutBase.GetAttachedFlyout(connector));
                Assert.True(flyout.IsOpen);
                return flyout;
            }
            T Find<T>(Flyout flyout, string name) where T : Control =>
                ((Control)flyout.Content).GetVisualDescendants().OfType<T>().Single(control => control.Name == name);
            void Click(Flyout flyout, string name)
            {
                Find<Button>(flyout, name).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Layout();
            }
            try
            {
                Layout();
                var connectors = panel.GetVisualDescendants().OfType<Button>().Where(button => button.Name == "InputPayloadConnector").ToArray();
                Assert.Equal(2, connectors.Length);
                var points = connectors.Select(button => button.TranslatePoint(new Point(9, 9), canvas).Value).ToArray();
                Assert.NotEqual(points[0].Y, points[1].Y);
                var pen = new Pen(Brushes.White, 4);
                Assert.All(points, point => Assert.Contains(canvas.Children.OfType<Avalonia.Controls.Shapes.Path>(),
                    line => line.Data.StrokeContains(pen, point)));
                var flyout = Open(0);
                Assert.DoesNotContain(((Control)flyout.Content).GetVisualDescendants().OfType<CheckBox>(),
                    check => check.Name?.StartsWith("OverridePayload_") == true);
                Assert.All(((Control)flyout.Content).GetVisualDescendants().OfType<ContentControl>()
                    .Where(control => control.Content is PropertyNode), control => Assert.True(control.IsEnabled));
                var text = ((Control)flyout.Content).GetVisualDescendants().OfType<TextBox>().ToList();
                if (usePicker)
                {
                    var picker = Find<AutoCompleteBox>(flyout, "StringListPicker");
                    if (useLabels)
                        Assert.Equal("", Assert.IsType<TextBlock>(picker.ItemTemplate.Build(null)).Text);
                    var remove = ((Control)flyout.Content).GetVisualDescendants().OfType<Button>()
                        .Single(button => button.Name == "RemoveStringListItem" && Equals(button.Tag, "default"));
                    remove.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Layout();
                    Assert.Equal(new[] { "Run", "Jump", "Disabled" }, picker.ItemsSource.Cast<string>());
                    Click(flyout, "ShowStringListChoices");
                    Assert.True(picker.IsDropDownOpen);
                    var suggestions = picker.GetVisualDescendants().OfType<Popup>().Single().Child
                        .GetVisualDescendants().OfType<ListBox>().Single();
                    Assert.Equal(new[] { "Run", "Jump", "Disabled" }, suggestions.Items.Cast<string>());
                    picker.Text = "ru";
                    Layout();
                    Assert.Equal("Run", Assert.Single(suggestions.Items.Cast<string>()));
                    suggestions.SelectedItem = "Run";
                    Layout();
                    Click(flyout, "AddStringListItem");
                    Assert.DoesNotContain("Run", picker.ItemsSource.Cast<string>());
                    Assert.Contains(Find<StackPanel>(flyout, "SelectedStringListItems").GetVisualDescendants().OfType<TextBlock>(),
                        block => block.Text == Label("Run"));
                    picker.Text = Label("Run");
                    Layout();
                    Assert.False(Find<Button>(flyout, "AddStringListItem").IsEnabled);
                    picker.Text = "missing";
                    Layout();
                    Assert.False(Find<Button>(flyout, "AddStringListItem").IsEnabled);
                    picker.Text = Label("Jump");
                    Layout();
                    picker.Focus();
                    window.KeyPress(Key.Enter, RawInputModifiers.None, default, null);
                    window.KeyRelease(Key.Enter, RawInputModifiers.None, default, null);
                    Layout();
                    remove = ((Control)flyout.Content).GetVisualDescendants().OfType<Button>()
                        .Single(button => button.Name == "RemoveStringListItem" && Equals(button.Tag, "Jump"));
                    remove.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Layout();
                    Assert.Contains("Jump", picker.ItemsSource.Cast<string>());
                    picker.Text = Label("Jump");
                    Layout();
                    Click(flyout, "AddStringListItem");
                }
                else
                {
                    var layers = text.Single(box => box.DataContext is PropertyNode { Name: "Layers" });
                    layers.Text = "Run";
                    layers.Text += "\n";
                    Layout();
                    Assert.EndsWith("\n", layers.Text);
                    layers.Text += "Jump";
                }
                text.Single(box => box.DataContext is PropertyNode { Name: "StartFrame" }).Text = "12";
                ((Control)flyout.Content).GetVisualDescendants().OfType<CheckBox>()
                    .Single(check => check.DataContext is PropertyNode { Name: "Loop" }).IsChecked = true;
                Layout();
                Assert.Null(root.EventGraph.Connections[0].PayloadValues);
                Click(flyout, "ApplyInputPayload");
                Assert.False(flyout.IsOpen);
                Assert.Equal(12, root.EventGraph.Connections[0].PayloadValues["StartFrame"].GetInt32());
                Assert.Equal(new[] { "Run", "Jump" }, root.EventGraph.Connections[0].PayloadValues["Layers"].Deserialize<List<string>>());
                Assert.True(root.EventGraph.Connections[0].PayloadValues["Loop"].GetBoolean());
                Assert.Null(root.EventGraph.Connections[1].PayloadValues);
                Assert.Equal(12, JsonSerializer.Deserialize<EventGraph>(saved).Connections[0].PayloadValues["StartFrame"].GetInt32());
                flyout = Open(0);
                Click(flyout, "ApplyInputPayload");
                Assert.True(history.Undo());
                Assert.Null(root.EventGraph.Connections[0].PayloadValues);
                Assert.True(history.Redo());
                Assert.Equal(12, root.EventGraph.Connections[0].PayloadValues["StartFrame"].GetInt32());
                flyout = Open(1);
                ((Control)flyout.Content).GetVisualDescendants().OfType<TextBox>()
                    .Single(box => box.DataContext is PropertyNode { Name: "StartFrame" }).Text = "7";
                Click(flyout, "CancelInputPayload");
                Assert.Null(root.EventGraph.Connections[1].PayloadValues);
                flyout = Open(1);
                Click(flyout, "ApplyInputPayload");
                Assert.Equal(3, root.EventGraph.Connections[1].PayloadValues.Count);
                Assert.Equal(3, root.EventGraph.Connections[1].PayloadValues["StartFrame"].GetInt32());
                Assert.False(root.EventGraph.Connections[1].PayloadValues["Loop"].GetBoolean());
                Assert.Equal(new[] { "default" }, root.EventGraph.Connections[1].PayloadValues["Layers"].Deserialize<List<string>>());
                flyout = Open(0);
                Click(flyout, "ResetInputPayload");
                Assert.Equal("3", ((Control)flyout.Content).GetVisualDescendants().OfType<TextBox>()
                    .Single(box => box.DataContext is PropertyNode { Name: "StartFrame" }).Text);
                Click(flyout, "ApplyInputPayload");
                Assert.Equal(3, root.EventGraph.Connections[0].PayloadValues["StartFrame"].GetInt32());
                Assert.False(root.EventGraph.Connections[0].PayloadValues["Loop"].GetBoolean());
                Assert.Equal(new[] { "default" }, root.EventGraph.Connections[0].PayloadValues["Layers"].Deserialize<List<string>>());
                Assert.True(history.Undo());
                Assert.Equal(12, root.EventGraph.Connections[0].PayloadValues["StartFrame"].GetInt32());
                root.ReadOnly = true;
                hooks.Shoot(new OpenComponentHook { Project = project, Component = root });
                flyout = Open(0);
                Assert.False(Find<Button>(flyout, "ApplyInputPayload").IsEnabled);
                Assert.All(((Control)flyout.Content).GetVisualDescendants().OfType<ContentControl>()
                    .Where(control => control.Content is PropertyNode), control => Assert.False(control.IsEnabled));
                panel.Dispose();
                Assert.False(flyout.IsOpen);
                Assert.Empty(errors);
            }
            finally
            {
                window.Close();
                typeof(ViewModelBase).GetProperty(nameof(ViewModelBase.ResourceModel)).SetValue(null, previous);
            }
        });
    }

    [Fact]
    public void LogicStatePayloadChoices_IncludePrivateChildrenUseIdsAndDisambiguateNames()
    {
        var logic = new Component { BaseInheritedComponent = CoreComponent.LogicComponent() };
        Component State(string id, string name, bool removed = false)
        {
            var state = new Component { BaseInheritedComponent = CoreComponent.LogicStateComponent(), Removed = removed };
            state.Properties.Add(new Property { Name = "ID", Value = id, Type = typeof(string) });
            state.Properties.Add(new Property { Name = "Name", Value = name, Type = typeof(string) });
            logic.Children.Add(state);
            return state;
        }
        var first = State("first-id", "Walk");
        State("second-id", "Walk");
        var jump = State("jump-id", "Jump");
        State("removed-id", "Removed", true);
        logic.Children.Add(new Component { BaseInheritedComponent = CoreComponent.EntityComponent() });
        var initializerType = typeof(CoreComponent).Assembly.GetType("TypeDCore.TypeDCoreInitializer", true);
        var initializer = Activator.CreateInstance(initializerType);
        void Configure(EventGraphPayloadPropertyHook payload) =>
            initializerType.GetMethod("ConfigureLogicStatesPayload", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(initializer, new object[] { payload });
        EventGraphPayloadPropertyHook Open() => new()
        {
            Target = logic, EventType = typeof(LogicStatesEvent),
            Property = new Property { Name = "States", Type = typeof(List<string>), Value = new List<string>() }
        };
        var hook = Open();
        Configure(hook);
        Assert.False(first.Public);
        Assert.Equal(new[] { "first-id", "second-id", "jump-id" }, hook.Property.DynamicOptions(null));
        Assert.Equal("Walk (first-id)", hook.Property.DynamicOptionLabel(null, "first-id"));
        Assert.Equal("Walk (second-id)", hook.Property.DynamicOptionLabel(null, "second-id"));
        Assert.Equal("Jump", hook.Property.DynamicOptionLabel(null, "jump-id"));
        jump.Properties.Single(property => property.Name == "Name").Value = "Leap";
        hook = Open();
        Configure(hook);
        Assert.Equal("Leap", hook.Property.DynamicOptionLabel(null, "jump-id"));
        Assert.Equal("missing-id", hook.Property.DynamicOptionLabel(null, "missing-id"));
        jump.Removed = true;
        hook = Open();
        Configure(hook);
        Assert.DoesNotContain("jump-id", hook.Property.DynamicOptions(null));
    }

    private static IPropertyModel Properties()
    {
        var model = (IPropertyModel)Activator.CreateInstance(typeof(Component).Assembly.GetType("TypeD.Models.PropertyModel", true));
        model.Register(new Int32PropertyDefinition());
        model.Register(new BooleanPropertyDefinition());
        model.Register(new StringListPropertyDefinition());
        return model;
    }

    private static Component Definition()
    {
        var root = new Component
        {
            ClassName = "PayloadOwner", Namespace = "GraphGame", Template = new EntityComponentTemplate(),
            BaseInheritedComponent = new Component
            {
                ClassName = nameof(GraphPayloadReceiver), Namespace = typeof(GraphPayloadReceiver).Namespace,
                BaseInheritedComponent = CoreComponent.EntityComponent()
            }
        };
        typeof(TypeD.Components.ComponentTemplate).GetProperty("Component").SetValue(root.Template, root);
        root.Template.Init();
        return root;
    }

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

    private sealed class InlineIntDefinition : Int32PropertyDefinition
    {
        public override IDataTemplate CreateTemplate() => new FuncDataTemplate<PropertyNode>((_, _) =>
        {
            var input = new TextBox();
            input.Bind(TextBox.TextProperty, new Binding(nameof(PropertyNode.Value)) { Mode = BindingMode.TwoWay });
            return input;
        });
    }

    private sealed class InlineBoolDefinition : BooleanPropertyDefinition
    {
        public override IDataTemplate CreateTemplate() => new FuncDataTemplate<PropertyNode>((_, _) =>
        {
            var input = new CheckBox();
            input.Bind(CheckBox.IsCheckedProperty, new Binding(nameof(PropertyNode.Value)) { Mode = BindingMode.TwoWay });
            return input;
        });
    }

    private static T Proxy<T>(Func<MethodInfo, object[], object> handler) where T : class
    {
        var proxy = DispatchProxy.Create<T, ComponentCreationTests.CallbackProxy>();
        ((ComponentCreationTests.CallbackProxy)(object)proxy).Callback = handler;
        return proxy;
    }
}

public class GraphPayloadEvent : TypeOEvent
{
    [TypeOProperty(Group = "Playback")]
    public int StartFrame { get; set; } = 3;
    [TypeOProperty(Group = "Playback")]
    public bool Loop { get; set; }
    [TypeOProperty(Group = "Playback")]
    public List<string> Layers { get; set; } = new() { "default" };
    public string Note { get; set; } = "constructor";
}

public class GraphPayloadReceiver : Entity
{
    protected virtual void InternalInitialize() { }
    [TypeOEvent]
    public EventSignal<GraphPayloadEvent> Typed { get; private set; }
    [TypeOEvent]
    public EventSignal<TypeOEvent> Trigger { get; private set; }
    public List<GraphPayloadEvent> Received { get; } = new();
    public List<TypeOEvent> Forwarded { get; } = new();
    public List<GraphPayloadEvent> Defaulted { get; } = new();
    [TypeOEventHandler]
    public void Receive(GraphPayloadEvent evt) => Received.Add(evt);
    [TypeOEventHandler]
    public void Forward(TypeOEvent evt) => Forwarded.Add(evt);
    [TypeOEventHandler]
    public void ReceiveDefaults(GraphPayloadEvent evt) => Defaulted.Add(evt);
}
