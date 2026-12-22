using System.Reflection;
using System.Text.Json;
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
using TypeDCore.Code.Logic;
using TypeDCore.Code.Scene;
using TypeDCore.Components;
using TypeDCore.View.Panels;
using TypeOEngine.Typedeaf.Core.Engine;
using TypeOEngine.Typedeaf.Core.Engine.Events;
using TypeOEngine.Typedeaf.Core.Attributes;
using TypeOEngine.Typedeaf.Core.Entities;
using TypeOEngine.Typedeaf.Core.Entities.Drawables;
using TypeOEngine.Typedeaf.Core.Entities.Interfaces;
using TypeOEngine.Typedeaf.Core.Interfaces;

namespace TypeOCoreTest;

[Collection("EditorStaticResources")]
public class EventGraphTests
{
    [Fact]
    public void AnimationRootPreview_InvokesConnectedChildInput()
    {
        var owner = Definition("PreviewOwner", runtimeBase: typeof(InstanceTimelineEntity));
        owner.Interfaces.Add(typeof(IAnimationPlayer));
        owner.Properties.Add(new Property
        {
            Name = nameof(IAnimationPlayer.Clip), Type = typeof(AnimationClip), GenerateCode = false,
            Value = new AnimationClip { Layers = new() { new() { Events = new()
            {
                new() { Name = "Footstep", Frame = 1 }
            } } } }
        });
        owner.EventGraph.Emitters.Add(new EventGraphPort
        {
            Name = "Footstep", EventType = typeof(TypeOEvent).FullName, TimelineOwned = true
        });
        var sound = new Component
        {
            ClassName = nameof(PreviewSoundEntity), Namespace = typeof(PreviewSoundEntity).Namespace,
            BaseInheritedComponent = CoreComponent.EntityComponent(), Template = new EntityComponentTemplate()
        };
        WithID(sound, "sound");
        owner.Children.Add(sound);
        typeof(Component).GetProperty(nameof(Component.ParentComponent)).SetValue(sound, owner);
        owner.EventGraph.Connections.Add(new EventConnection
        {
            Source = EventGraph.SelfKey, Signal = "Footstep", EventType = typeof(TypeOEvent).FullName,
            Target = "sound", Input = "Play"
        });
        var (user, generated) = new TestCode(owner).Output();
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES"))
            .Split(Path.PathSeparator).Select(path => MetadataReference.CreateFromFile(path))
            .Append(MetadataReference.CreateFromFile(typeof(Entity).Assembly.Location))
            .Append(MetadataReference.CreateFromFile(typeof(InstanceTimelineEntity).Assembly.Location));
        var compilation = CSharpCompilation.Create("TimelineRoot" + Guid.NewGuid().ToString("N"),
            new[] { user, generated }.Select(source => CSharpSyntaxTree.ParseText(source)),
            references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var output = new MemoryStream();
        var result = compilation.Emit(output);
        Assert.True(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
        var type = Assembly.Load(output.ToArray()).GetType(owner.FullName, true);
        var engine = (TypeO)TypeO.Create<EventSystemTests.EventGame>("Timeline root graph");
        engine.Start();
        try
        {
            var scene = ((EventSystemTests.EventGame)engine.Context.Game).Scene;
            var animation = (InstanceTimelineEntity)scene.Entities.Create(type, "root");
            var child = animation.Entities.GetEntityByID<PreviewSoundEntity>(
                ((TypeOEngine.Typedeaf.Core.Engine.Interfaces.IHasParent)animation).FullParentPath + animation.ID + "/sound");
            animation.EmitPreviewEvents(new[] { "Footstep" });
            Assert.Equal(1, child.Plays);
        }
        finally { engine.Context.Exit(); }
    }

    [Fact]
    public void AnimationInstanceMarker_GeneratesSubscriptionToInstanceSignal()
    {
        var owner = Definition("TimelineOwner");
        var animation = new Component
        {
            ClassName = nameof(InstanceTimelineEntity), Namespace = typeof(InstanceTimelineEntity).Namespace,
            BaseInheritedComponent = CoreComponent.EntityComponent(),
            Template = new EntityComponentTemplate(), Interfaces = new() { typeof(IAnimationPlayer) }
        };
        WithID(animation, "animation");
        animation.Properties.Add(new Property
        {
            Name = nameof(IAnimationPlayer.Clip), Type = typeof(AnimationClip), GenerateCode = false,
            Value = new AnimationClip { Layers = new() { new() { Events = new()
            {
                new() { Name = "Footstep", Frame = 1 }
            } } } }
        });
        owner.Children.Add(animation);
        typeof(Component).GetProperty(nameof(Component.ParentComponent)).SetValue(animation, owner);
        owner.EventGraph.Connections.Add(new EventConnection
        {
            Source = "animation", Signal = "Footstep", EventType = typeof(TypeOEvent).FullName, Handler = "OnFootstep"
        });
        var (user, generated) = new TestCode(owner).Output();
        Assert.Contains("GetOrCreateLocalSignal<global::TypeOEngine.Typedeaf.Core.Engine.Events.TypeOEvent>(\"Footstep\")", generated);
        var handlers = """
            namespace GraphGame
            {
                partial class TimelineOwner
                {
                    public int Calls { get; private set; }
                    partial void OnFootstep(global::TypeOEngine.Typedeaf.Core.Engine.Events.TypeOEvent e) { Calls++; }
                }
            }
            """;
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES"))
            .Split(Path.PathSeparator).Select(path => MetadataReference.CreateFromFile(path))
            .Append(MetadataReference.CreateFromFile(typeof(Entity).Assembly.Location))
            .Append(MetadataReference.CreateFromFile(typeof(InstanceTimelineEntity).Assembly.Location));
        var compilation = CSharpCompilation.Create("TimelineGraph" + Guid.NewGuid().ToString("N"),
            new[] { user, generated, handlers }.Select(source => CSharpSyntaxTree.ParseText(source)),
            references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var output = new MemoryStream();
        var result = compilation.Emit(output);
        Assert.True(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
        var type = Assembly.Load(output.ToArray()).GetType(owner.FullName, true);
        var engine = (TypeO)TypeO.Create<EventSystemTests.EventGame>("Timeline graph");
        engine.Start();
        try
        {
            var scene = ((EventSystemTests.EventGame)engine.Context.Game).Scene;
            var first = scene.Entities.Create(type, "first");
            var second = scene.Entities.Create(type, "second");
            var source = ((Entity)first).Entities.GetEntityByID<InstanceTimelineEntity>(
                ((TypeOEngine.Typedeaf.Core.Engine.Interfaces.IHasParent)first).FullParentPath + first.ID + "/animation");
            source.EmitPreviewEvents(new[] { "Footstep" });
            Assert.Equal(1, type.GetProperty("Calls").GetValue(first));
            Assert.Equal(0, type.GetProperty("Calls").GetValue(second));
        }
        finally { engine.Context.Exit(); }
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("duplicate", false)]
    [InlineData("", true)]
    [InlineData("$global", true)]
    public Task OpeningSceneWithInvalidNodeKeysShowsValidationInsteadOfCrashing(string key, bool repeater)
        => AvaloniaTestSession.Run(() =>
        {
            var project = ComponentCreationTests.MakeProject();
            var root = Definition("InvalidIdentifiers", scene: true);
            if (repeater)
                root.EventGraph.Nodes.Add(new EventGraphNode { Key = key, Repeater = EventRepeaterKind.PassThrough });
            else
            {
                var child = Definition("ImportedAnimation");
                WithID(child, key);
                root.Children.Add(child);
                if (key == "duplicate")
                {
                    var second = Definition("OtherAnimation");
                    WithID(second, key);
                    root.Children.Add(second);
                }
            }
            var hooks = (IHookModel)Activator.CreateInstance(typeof(Component).Assembly.GetType("TypeD.Models.HookModel", true));
            var selection = Proxy<INodeSelectionModel>((method, _) => method.Name switch
            {
                "get_Project" => project, "get_OpenedComponent" => root, _ => null
            });
            var resources = Proxy<IResourceModel>((method, _) => method.GetGenericArguments()[0] == typeof(IHookModel)
                ? hooks : method.GetGenericArguments()[0] == typeof(INodeSelectionModel) ? selection
                : throw new InvalidOperationException(method.Name));
            using var panel = new GraphPanel(project, resources);
            Assert.False(string.IsNullOrWhiteSpace(panel.FindControl<TextBlock>("ValidationMessage").Text));
            var canvas = panel.FindControl<Canvas>("GraphCanvas");
            Assert.False(canvas.IsEnabled);
            Assert.Empty(canvas.Children);
            Assert.False(panel.CreateToolbarControl().IsEnabled);
            Assert.All(root.Children, child => Assert.Equal(key, child.ID));
        });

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
    public void AuthoredEventPortsGenerateReusableDefinitionsAndUserHandlerBodies(bool logic)
    {
        var component = logic
            ? new Component
            {
                ClassName = "AuthoredLogic", Namespace = "GraphGame",
                BaseInheritedComponent = CoreComponent.LogicComponent(), Template = new LogicComponentTemplate()
            }
            : Definition("AuthoredEntity");
        typeof(TypeD.Components.ComponentTemplate).GetProperty("Component").SetValue(component.Template, component);
        component.Template.Init();
        WithID(component, "authored");
        var ping = typeof(EventSystemTests.Ping).FullName;
        component.EventGraph.Inputs.Add(new EventGraphPort { Name = "AcceptPing", EventType = ping });
        component.EventGraph.Emitters.Add(new EventGraphPort { Name = "SendPing", EventType = ping });
        var owner = Definition("AuthoredOwner");
        owner.Children.Add(component);
        owner.EventGraph.Connections.Add(new EventConnection
        {
            Source = "authored", Signal = "SendPing", EventType = ping, Target = "authored", Input = "AcceptPing"
        });
        var directory = Path.Combine(Path.GetTempPath(), "TypeOAuthoredEvents-" + Guid.NewGuid().ToString("N"));
        var project = ComponentCreationTests.MakeProject();
        typeof(Project).GetProperty(nameof(Project.Location)).SetValue(project, directory);
        var code = component.Template.Code;
        typeof(TypeD.Code.Codalyzer).GetProperty("Project").SetValue(code, project);
        try
        {
            code.Init();
            code.Generate();
            code.Save();
            var source = File.ReadAllText(code.FilePath());
            var generated = File.ReadAllText(code.FilePathTypeD());
            Assert.Contains("public void AcceptPing(", generated);
            Assert.Contains("TypeOEventHandler", generated);
            Assert.Contains("SendPing", generated);
            Assert.Contains("TypeOEvent]", generated);
            var stub = $"partial void Handle_AcceptPing(global::TypeOCoreTest.EventSystemTests.Ping e){Environment.NewLine}        {{{Environment.NewLine}        }}";
            Assert.Contains(stub, source);
            source = source.Replace(stub,
                $"public int Calls;{Environment.NewLine}        partial void Handle_AcceptPing(global::TypeOCoreTest.EventSystemTests.Ping e){Environment.NewLine}        {{{Environment.NewLine}            Calls++;{Environment.NewLine}        }}");
            File.WriteAllText(code.FilePath(), source);
            code.Save();
            Assert.Equal(source, File.ReadAllText(code.FilePath()));
            var ownerCode = new TestCode(owner).Output();
            var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES"))
                .Split(Path.PathSeparator).Select(path => MetadataReference.CreateFromFile(path))
                .Append(MetadataReference.CreateFromFile(typeof(Entity).Assembly.Location))
                .Append(MetadataReference.CreateFromFile(typeof(EventSystemTests).Assembly.Location));
            var compilation = CSharpCompilation.Create("AuthoredEvents" + Guid.NewGuid().ToString("N"),
                new[] { source, generated, ownerCode.User, ownerCode.Generated }.Select(text => CSharpSyntaxTree.ParseText(text)),
                references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
            using var output = new MemoryStream();
            var result = compilation.Emit(output);
            Assert.True(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
            var assembly = Assembly.Load(output.ToArray());
            var type = assembly.GetType(component.FullName, true);
            Assert.Contains(EventInput.GetDefinitions(type), input => input.Name == "AcceptPing");
            Assert.Contains(EventSignal.GetDefinitions(type), signal => signal.Name == "SendPing");
            var engine = (TypeO)TypeO.Create<EventSystemTests.EventGame>("Authored graph events");
            engine.Start();
            try
            {
                var scene = ((EventSystemTests.EventGame)engine.Context.Game).Scene;
                var parent = scene.Entities.Create<EventSystemTests.Node>("parent");
                var ownerType = assembly.GetType(owner.FullName, true);
                TypeOObject Child(Entity entity)
                {
                    var path = ((TypeOEngine.Typedeaf.Core.Engine.Interfaces.IHasParent)entity).FullParentPath + entity.ID + "/authored";
                    return logic ? entity.Logics.GetLogicByID<TypeOEngine.Typedeaf.Core.Logic>(path)
                        : entity.Entities.GetEntityByID<Entity>(path);
                }
                var first = Child((Entity)parent.Entities.Create(ownerType, "first"));
                var second = Child((Entity)parent.Entities.Create(ownerType, "second"));
                first.Events.GetSignal<EventSystemTests.Ping>("SendPing").Emit(new EventSystemTests.Ping());
                Assert.Equal(1, type.GetField("Calls").GetValue(first));
                Assert.Equal(0, type.GetField("Calls").GetValue(second));
                second.Events.GetSignal<EventSystemTests.Ping>("SendPing").Emit(new EventSystemTests.Ping());
                Assert.Equal(1, type.GetField("Calls").GetValue(second));
            }
            finally { engine.Context.Exit(); }
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true); }
    }

    [Theory]
    [InlineData("bad name", null)]
    [InlineData("Pause", null)]
    [InlineData("Initialize", null)]
    [InlineData("Receive", "Not.An.Event")]
    public void AuthoredEventPortsRejectInvalidDefinitionsWithoutConnections(string name, string payload)
    {
        var component = Definition("InvalidPorts", runtimeBase: typeof(SignalGraphEntity));
        component.EventGraph.Inputs.Add(new EventGraphPort { Name = name, EventType = payload ?? typeof(TypeOEvent).FullName });
        Assert.Throws<InvalidOperationException>(() => new TestCode(component).Output());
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

    [Fact]
    public void GeneratedConnectionsResolveLogicChildren()
    {
        var owner = Definition("LogicOwner", runtimeBase: typeof(SignalGraphEntity));
        var logic = new Component
        {
            ClassName = nameof(SignalGraphLogic),
            Namespace = typeof(SignalGraphLogic).Namespace,
            BaseInheritedComponent = CoreComponent.LogicComponent()
        };
        WithID(logic, "logic");
        owner.Children.Add(logic);
        var ping = typeof(EventSystemTests.Ping).FullName;
        owner.EventGraph.Connections.AddRange(new[]
        {
            new EventConnection { Source = "logic", Signal = "Pulse", Target = "", Input = "Receive", EventType = ping },
            new EventConnection { Source = "", Signal = "Pulse", Target = "logic", Input = "Receive", EventType = ping }
        });

        var (user, generated) = new TestCode(owner).Output();
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES"))
            .Split(Path.PathSeparator).Select(path => MetadataReference.CreateFromFile(path))
            .Append(MetadataReference.CreateFromFile(typeof(Entity).Assembly.Location))
            .Append(MetadataReference.CreateFromFile(typeof(SignalGraphLogic).Assembly.Location));
        var compilation = CSharpCompilation.Create("LogicGraph" + Guid.NewGuid().ToString("N"),
            new[] { user, generated }.Select(source => CSharpSyntaxTree.ParseText(source)), references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var output = new MemoryStream();
        var result = compilation.Emit(output);
        Assert.True(result.Success, string.Join(Environment.NewLine, result.Diagnostics));

        var type = Assembly.Load(output.ToArray()).GetType("GraphGame.LogicOwner", true);
        var engine = (TypeO)TypeO.Create<EventSystemTests.EventGame>("Logic graph codegen");
        engine.Start();
        try
        {
            var scene = ((EventSystemTests.EventGame)engine.Context.Game).Scene;
            var parent = scene.Entities.Create<EventSystemTests.Node>("parent");
            var instance = parent.Entities.Create(type, "owner");
            var logicInstance = ((Entity)instance).Logics.Get<SignalGraphLogic>().Single();

            logicInstance.Pulse.Emit(new EventSystemTests.Ping());
            Assert.Equal(1, ((SignalGraphEntity)instance).InputCalls);
            ((SignalGraphEntity)instance).Pulse.Emit(new EventSystemTests.Ping());
            Assert.Equal(1, logicInstance.ReceiveCalls);
        }
        finally { engine.Context.Exit(); }
    }

    [Fact]
    public void LogicStatesGenerateLifecycleMethodsAndGraphInputs()
    {
            var logic = new Component
            {
                ClassName = "StatefulLogic", Namespace = "GraphGame",
                BaseInheritedComponent = CoreComponent.LogicComponent(),
                Template = new LogicComponentTemplate()
            };
            WithID(logic, "logic");
            typeof(TypeD.Components.ComponentTemplate).GetProperty("Component").SetValue(logic.Template, logic);
            logic.Template.Init();
            Component State(string id, bool initiallyActive)
            {
                var state = CoreComponent.LogicStateComponent();
                WithID(state, id);
                state.Properties.Add(new Property { Name = "Name", Type = typeof(string), Value = id });
                state.Properties.Add(new Property { Name = "InitiallyActive", Type = typeof(bool), Value = initiallyActive });
                state.Public = true;
                typeof(Component).GetProperty(nameof(Component.ParentComponent)).SetValue(state, logic);
                logic.Children.Add(state);
                return state;
            }
            var walk = State("walk", true);
            State("jump", false);
            logic.EventGraph.Connections.Add(new EventConnection
            {
                Source = "", Signal = "OnActivated", EventType = typeof(TypeOEvent).FullName,
                Target = "jump", Input = "$state:Toggle:jump"
            });
            var owner = Definition("StateOwner", runtimeBase: typeof(SignalGraphEntity));
            owner.Children.Add(logic);
            typeof(Component).GetProperty(nameof(Component.ParentComponent)).SetValue(logic, owner);
            owner.EventGraph.Connections.AddRange(new[]
            {
                new EventConnection { Source = "", Signal = "Pulse", EventType = typeof(EventSystemTests.Ping).FullName,
                    Target = "logic", Input = "$state:Activate:walk" },
                new EventConnection { Source = "", Signal = "OtherPulse", EventType = typeof(EventSystemTests.Ping).FullName,
                    Target = "logic", Input = "$state:Deactivate:walk" }
            });
            foreach (var action in new[] { "Activate", "Deactivate", "Toggle" })
            {
                var name = action + "Selected";
                owner.EventGraph.Emitters.Add(new EventGraphPort { Name = name, EventType = typeof(TypeOEvent).FullName });
                owner.EventGraph.Connections.Add(new EventConnection
                {
                    Signal = name, EventType = typeof(TypeOEvent).FullName, Target = "logic", Input = action + "States",
                    PayloadValues = new() { ["States"] = JsonSerializer.SerializeToElement(new[] { "walk", "jump" }) }
                });
            }
            owner.EventGraph.Emitters.Add(new EventGraphPort { Name = "EmptySelection", EventType = typeof(TypeOEvent).FullName });
            owner.EventGraph.Connections.Add(new EventConnection
            {
                Signal = "EmptySelection", EventType = typeof(TypeOEvent).FullName, Target = "logic", Input = "ToggleStates"
            });
            var directory = Path.Combine(Path.GetTempPath(), "TypeOLogicStates-" + Guid.NewGuid().ToString("N"));
            var project = ComponentCreationTests.MakeProject();
            typeof(Project).GetProperty(nameof(Project.Location)).SetValue(project, directory);
            var code = new LogicCode(logic);
            typeof(TypeD.Code.Codalyzer).GetProperty("Project").SetValue(code, project);
            var definition = new TypeD.Models.Data.PropertyDefinitions.StringListPropertyDefinition();
            var properties = Proxy<IPropertyModel>((method, args) =>
                method.Name == nameof(IPropertyModel.Get) && (Type)args[0] == typeof(List<string>) ? definition : null);
            var resources = Proxy<IResourceModel>((_, _) => properties);
            var resourceProperty = typeof(TypeD.ViewModel.ViewModelBase).GetProperty("ResourceModel");
            var previousResources = resourceProperty.GetValue(null);
            resourceProperty.SetValue(null, resources);
            try
            {
                code.Init();
                code.Generate();
                code.Save();
                var userCode = File.ReadAllText(code.FilePath());
                Assert.Contains("State_walk_Enter", userCode);
                code.Save();
                Assert.Equal(userCode, File.ReadAllText(code.FilePath()));
                string Instrument(string source, string method, string arguments, string counter)
                {
                    var stub = $"private void {method}({arguments}){Environment.NewLine}        {{{Environment.NewLine}        }}";
                    Assert.Contains(stub, source);
                    return source.Replace(stub, $"private void {method}({arguments}){Environment.NewLine}        {{{Environment.NewLine}            {counter}++;{Environment.NewLine}        }}");
                }
                userCode = Instrument(userCode, "State_walk_Enter", "", "WalkEnter");
                userCode = Instrument(userCode, "State_walk_Update", "double dt", "WalkUpdate");
                userCode = Instrument(userCode, "State_walk_Exit", "", "WalkExit");
                walk.Public = false;
                Assert.Throws<InvalidOperationException>(() => new TestCode(owner).Output());
                walk.Public = true;
                var ownerCode = new TestCode(owner).Output();
                var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES"))
                    .Split(Path.PathSeparator).Select(path => MetadataReference.CreateFromFile(path))
                    .Append(MetadataReference.CreateFromFile(typeof(Entity).Assembly.Location))
                    .Append(MetadataReference.CreateFromFile(typeof(SignalGraphEntity).Assembly.Location));
                var compilation = CSharpCompilation.Create("LogicStates" + Guid.NewGuid().ToString("N"),
                    new[] { userCode, File.ReadAllText(code.FilePathTypeD()), ownerCode.User, ownerCode.Generated,
                        "namespace GraphGame { partial class StatefulLogic { public int WalkEnter, WalkUpdate, WalkExit; } }" }
                        .Select(source => CSharpSyntaxTree.ParseText(source)), references,
                    new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
                using var output = new MemoryStream();
                var result = compilation.Emit(output);
                Assert.True(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
                var ownerType = Assembly.Load(output.ToArray()).GetType("GraphGame.StateOwner", true);
                var engine = (TypeO)TypeO.Create<EventSystemTests.EventGame>("Logic states");
                engine.Start();
                try
                {
                    var scene = ((EventSystemTests.EventGame)engine.Context.Game).Scene;
                    var parent = scene.Entities.Create<EventSystemTests.Node>("parent");
                    var instance = (SignalGraphEntity)parent.Entities.Create(ownerType, "owner");
                    var runtime = instance.Logics.Get<TypeOEngine.Typedeaf.Core.Logic>().Single();
                    int Count(string name) => (int)runtime.GetType().GetField(name).GetValue(runtime);
                    Assert.True(runtime.IsStateActive("walk"));
                    Assert.Equal(1, Count("WalkEnter"));
                    Assert.Throws<InvalidOperationException>(() => runtime.ActivateState("missing"));
                    Assert.False(runtime.IsStateActive("jump"));
                    scene.UpdateLoop.Update(0.1);
                    scene.UpdateLoop.Update(0.1);
                    Assert.True(Count("WalkUpdate") > 0);
                    runtime.Pause = true;
                    var updates = Count("WalkUpdate");
                    scene.UpdateLoop.Update(0.1);
                    Assert.Equal(updates, Count("WalkUpdate"));
                    runtime.SetActive();
                    Assert.True(runtime.IsStateActive("jump"));
                    Assert.True(runtime.IsStateActive("walk"));
                    instance.OtherPulse.Emit(new EventSystemTests.Ping());
                    Assert.False(runtime.IsStateActive("walk"));
                    Assert.Equal(1, Count("WalkExit"));
                    instance.Pulse.Emit(new EventSystemTests.Ping());
                    Assert.True(runtime.IsStateActive("walk"));
                    Assert.Equal(2, Count("WalkEnter"));
                    instance.Events.GetSignal<TypeOEvent>("ActivateSelected").Emit(new TypeOEvent());
                    Assert.True(runtime.IsStateActive("walk"));
                    Assert.True(runtime.IsStateActive("jump"));
                    instance.Events.GetSignal<TypeOEvent>("DeactivateSelected").Emit(new TypeOEvent());
                    Assert.False(runtime.IsStateActive("walk"));
                    Assert.False(runtime.IsStateActive("jump"));
                    instance.Events.GetSignal<TypeOEvent>("ToggleSelected").Emit(new TypeOEvent());
                    Assert.True(runtime.IsStateActive("walk"));
                    Assert.True(runtime.IsStateActive("jump"));
                    instance.Events.GetSignal<TypeOEvent>("EmptySelection").Emit(new TypeOEvent());
                    Assert.True(runtime.IsStateActive("walk"));
                    Assert.True(runtime.IsStateActive("jump"));
                    runtime.ToggleState("walk");
                    Assert.False(runtime.IsStateActive("walk"));
                    Assert.Equal(3, Count("WalkExit"));
                    runtime.ActivateState("walk");
                    instance.Logics.Destroy(runtime);
                    Assert.Equal(4, Count("WalkExit"));
                    Assert.Throws<InvalidOperationException>(() => runtime.ActivateState("walk"));
                }
                finally { engine.Context.Exit(); }
                walk.Removed = true;
                logic.EventGraph.Connections.Clear();
                code.Generate();
                code.Save();
                Assert.Contains("State_walk_Enter", File.ReadAllText(code.FilePath()));
            }
            finally
            {
                resourceProperty.SetValue(null, previousResources);
                if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
            }
    }

    [Fact]
    public void ConditionRepeaterInLogicEvaluatesOnlyWhenTriggered()
    {
        var logic = new Component
        {
            ClassName = "ConditionalLogic", Namespace = "GraphGame",
            BaseInheritedComponent = CoreComponent.LogicComponent(), Template = new LogicComponentTemplate()
        };
        typeof(TypeD.Components.ComponentTemplate).GetProperty("Component").SetValue(logic.Template, logic);
        logic.Template.Init();
        var state = CoreComponent.LogicStateComponent();
        WithID(state, "walk");
        logic.Children.Add(state);
        typeof(Component).GetProperty(nameof(Component.ParentComponent)).SetValue(state, logic);
        logic.EventGraph.Nodes.Add(new EventGraphNode { Key = "$condition-test", CustomConditionName = "Can walk" });
        logic.EventGraph.Connections.Add(new EventConnection
        {
            Source = "$condition-test", Signal = "BecameTrue", EventType = typeof(TypeOEvent).FullName,
            Target = "walk", Input = "$state:Activate:walk"
        });
        logic.EventGraph.Connections.Add(new EventConnection
        {
            Source = "", Signal = "OnActivated", EventType = typeof(TypeOEvent).FullName,
            Target = "$condition-test", Input = "Trigger"
        });
        var copy = new EventGraph(logic.EventGraph);
        Assert.Equal("Can walk", Assert.Single(copy.Nodes).CustomConditionName);
        var json = System.Text.Json.JsonSerializer.Serialize(copy);
        Assert.Equal("Can walk", Assert.Single(System.Text.Json.JsonSerializer.Deserialize<EventGraph>(json).Nodes).CustomConditionName);
        var directory = Path.Combine(Path.GetTempPath(), "TypeOConditions-" + Guid.NewGuid().ToString("N"));
        var project = ComponentCreationTests.MakeProject();
        typeof(Project).GetProperty(nameof(Project.Location)).SetValue(project, directory);
        var code = new LogicCode(logic);
        typeof(TypeD.Code.Codalyzer).GetProperty("Project").SetValue(code, project);
        try
        {
            code.Init();
            code.Generate();
            code.Save();
            var userCode = File.ReadAllText(code.FilePath());
            Assert.Contains("private bool Condition_Canwalk()", userCode);
            code.Save();
            Assert.Equal(userCode, File.ReadAllText(code.FilePath()));
            var instrumented = userCode.Replace("return false;", "Evaluations++; return ConditionValue;");
            var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES"))
                .Split(Path.PathSeparator).Select(path => MetadataReference.CreateFromFile(path))
                .Append(MetadataReference.CreateFromFile(typeof(Entity).Assembly.Location));
            var compilation = CSharpCompilation.Create("ConditionGraph" + Guid.NewGuid().ToString("N"),
                new[] { instrumented, File.ReadAllText(code.FilePathTypeD()),
                    "namespace GraphGame { partial class ConditionalLogic { public bool ConditionValue; public int Evaluations; } }" }
                    .Select(source => CSharpSyntaxTree.ParseText(source)), references,
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
            using var output = new MemoryStream();
            var result = compilation.Emit(output);
            Assert.True(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
            var type = Assembly.Load(output.ToArray()).GetType("GraphGame.ConditionalLogic", true);
            var engine = (TypeO)TypeO.Create<EventSystemTests.EventGame>("Condition repeater");
            engine.Start();
            try
            {
                var scene = ((EventSystemTests.EventGame)engine.Context.Game).Scene;
                var parent = scene.Entities.Create<EventSystemTests.Node>("parent");
                var runtime = parent.Logics.Create(type, "logic");
                var value = type.GetField("ConditionValue");
                void Update() => scene.UpdateLoop.Update(0.1);
                Update();
                Update();
                Assert.False(runtime.IsStateActive("walk"));
                value.SetValue(runtime, true);
                Update();
                Assert.False(runtime.IsStateActive("walk"));
                Assert.Equal(0, type.GetField("Evaluations").GetValue(runtime));
                runtime.OnActivated.Emit(new TypeOEvent());
                Assert.True(runtime.IsStateActive("walk"));
                runtime.DeactivateState("walk");
                Update();
                Assert.False(runtime.IsStateActive("walk"));
                value.SetValue(runtime, false);
                Update();
                value.SetValue(runtime, true);
                runtime.Pause = true;
                Update();
                Assert.False(runtime.IsStateActive("walk"));
                runtime.Pause = false;
                Update();
                Assert.False(runtime.IsStateActive("walk"));
                var second = parent.Logics.Create(type, "second");
                value.SetValue(second, true);
                Update();
                Update();
                Assert.False(second.IsStateActive("walk"));
                second.OnActivated.Emit(new TypeOEvent());
                Assert.True(second.IsStateActive("walk"));

                void Trigger() => runtime.OnActivated.Emit(new TypeOEvent());
                runtime.DeactivateState("walk");
                value.SetValue(runtime, false);
                Trigger();
                Assert.False(runtime.IsStateActive("walk"));
                value.SetValue(runtime, true);
                Trigger();
                Assert.True(runtime.IsStateActive("walk"));
                runtime.DeactivateState("walk");
                Trigger();
                Assert.True(runtime.IsStateActive("walk"));
                runtime.DeactivateState("walk");
                Update();
                Assert.False(runtime.IsStateActive("walk"));
                runtime.Pause = true;
                value.SetValue(runtime, false);
                Trigger();
                Assert.False(runtime.IsStateActive("walk"));
                value.SetValue(runtime, true);
                Trigger();
                Assert.True(runtime.IsStateActive("walk"));
                runtime.DeactivateState("walk");
                runtime.Pause = false;
                Update();
                Assert.False(runtime.IsStateActive("walk"));
            }
            finally { engine.Context.Exit(); }
            copy.Nodes[0].CustomConditionName = "Renamed";
            logic.EventGraph.Nodes[0].CustomConditionName = "Renamed";
            code.Generate();
            code.Save();
            var renamedCode = File.ReadAllText(code.FilePath());
            Assert.Contains("private bool Condition_Renamed()", renamedCode);
            Assert.DoesNotContain("private bool Condition_Canwalk()", renamedCode);
            logic.EventGraph.Nodes.Clear();
            logic.EventGraph.Connections.Clear();
            code.Generate();
            code.Save();
            Assert.Equal(renamedCode, File.ReadAllText(code.FilePath()));
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true); }
    }

    [Theory]
    [InlineData("Entity")]
    [InlineData("Scene")]
    [InlineData("Drawable")]
    [InlineData("EntityData")]
    [InlineData("Logic")]
    public void ConditionRepeatersGeneratePreservedMethodsAndTriggerInEveryComponentGraph(string kind)
    {
        var inherited = kind switch
        {
            "Entity" => CoreComponent.EntityComponent(),
            "Scene" => CoreComponent.SceneComponent(),
            "Drawable" => CoreComponent.DrawableComponent(),
            "EntityData" => CoreComponent.EntityDataComponent(),
            "Logic" => CoreComponent.LogicComponent(),
            _ => throw new InvalidOperationException(kind)
        };
        var component = new Component
        {
            ClassName = "ConditionOwner" + kind, Namespace = "GraphGame", BaseInheritedComponent = inherited,
            Template = (TypeD.Components.ComponentTemplate)Activator.CreateInstance(inherited.Template.GetType())
        };
        typeof(TypeD.Components.ComponentTemplate).GetProperty("Component").SetValue(component.Template, component);
        component.Template.Init();
        var node = new EventGraphNode { Key = "$condition-check", CustomConditionName = "Ready" };
        component.EventGraph.Nodes.Add(node);
        var payload = typeof(TypeOEvent).FullName;
        component.EventGraph.Emitters.Add(new EventGraphPort { Name = "Check", EventType = payload });
        component.EventGraph.Inputs.Add(new EventGraphPort { Name = "Passed", EventType = payload });
        component.EventGraph.Connections.AddRange(new[]
        {
            new EventConnection { Source = "", Signal = "Check", EventType = payload, Target = node.Key, Input = "Trigger" },
            new EventConnection { Source = node.Key, Signal = "BecameTrue", EventType = payload, Target = "", Input = "Passed" }
        });
        var directory = Path.Combine(Path.GetTempPath(), "TypeOConditionRepeater-" + Guid.NewGuid().ToString("N"));
        var project = ComponentCreationTests.MakeProject();
        typeof(Project).GetProperty(nameof(Project.Location)).SetValue(project, directory);
        var code = component.Template.Code;
        typeof(TypeD.Code.Codalyzer).GetProperty("Project").SetValue(code, project);
        try
        {
            code.Init();
            code.Generate();
            code.Save();
            var source = File.ReadAllText(code.FilePath());
            Assert.Contains("private bool Condition_Ready()", source);
            source = source.Replace("return false;", "Evaluations++; return ConditionValue;");
            var declaration = CSharpSyntaxTree.ParseText(source).GetRoot().DescendantNodes()
                .OfType<Microsoft.CodeAnalysis.CSharp.Syntax.ClassDeclarationSyntax>().Single();
            source = source.Insert(declaration.CloseBraceToken.SpanStart,
                $"    public bool ConditionValue;{Environment.NewLine}        public int Evaluations, Outputs;{Environment.NewLine}        public string MethodName => nameof(Condition_Ready);{Environment.NewLine}    ");
            var handler = $"partial void Handle_Passed(global::TypeOEngine.Typedeaf.Core.Engine.Events.TypeOEvent e){Environment.NewLine}        {{{Environment.NewLine}        }}";
            Assert.Contains(handler, source);
            source = source.Replace(handler,
                $"partial void Handle_Passed(global::TypeOEngine.Typedeaf.Core.Engine.Events.TypeOEvent e){Environment.NewLine}        {{{Environment.NewLine}            if (!object.ReferenceEquals(e.Sender, this)) throw new System.Exception(\"Wrong sender\");{Environment.NewLine}            Outputs++;{Environment.NewLine}        }}");
            File.WriteAllText(code.FilePath(), source);
            node.CustomConditionName = "Renamed";
            code.Generate();
            code.Save();
            source = File.ReadAllText(code.FilePath());
            Assert.Contains("private bool Condition_Renamed()", source);
            Assert.DoesNotContain("private bool Condition_Ready()", source);
            Assert.True(source.Contains("nameof(Condition_Renamed)", StringComparison.Ordinal), source);
            Assert.Contains("Evaluations++; return ConditionValue;", source);
            code.Save();
            Assert.Equal(source, File.ReadAllText(code.FilePath()));
            var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES"))
                .Split(Path.PathSeparator).Select(path => MetadataReference.CreateFromFile(path))
                .Append(MetadataReference.CreateFromFile(typeof(Entity).Assembly.Location));
            var compilation = CSharpCompilation.Create("ConditionRepeaters" + Guid.NewGuid().ToString("N"),
                new[] { source, File.ReadAllText(code.FilePathTypeD()) }.Select(text => CSharpSyntaxTree.ParseText(text)),
                references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
            using var output = new MemoryStream();
            var result = compilation.Emit(output);
            Assert.True(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
            var type = Assembly.Load(output.ToArray()).GetType(component.FullName, true);
            var engine = (TypeO)TypeO.Create<EventSystemTests.EventGame>("Condition repeater " + kind);
            engine.Start();
            try
            {
                var scene = ((EventSystemTests.EventGame)engine.Context.Game).Scene;
                var parent = scene.Entities.Create<EventSystemTests.Node>("parent");
                var runtime = (TypeOObject)Activator.CreateInstance(type);
                engine.Context.InitializeObject(runtime, parent);
                void Trigger() => runtime.Events.GetSignal<TypeOEvent>("Check").Emit(new TypeOEvent());
                Trigger();
                Assert.Equal(1, type.GetField("Evaluations").GetValue(runtime));
                Assert.Equal(0, type.GetField("Outputs").GetValue(runtime));
                type.GetField("ConditionValue").SetValue(runtime, true);
                if (runtime is IUpdatable updatable) scene.UpdateLoop.Push(updatable);
                scene.UpdateLoop.Update(0.1);
                scene.UpdateLoop.Update(0.1);
                Assert.Equal(1, type.GetField("Evaluations").GetValue(runtime));
                Assert.Equal(0, type.GetField("Outputs").GetValue(runtime));
                Trigger();
                Trigger();
                if (runtime is IUpdatable paused) paused.Pause = true;
                Trigger();
                Assert.Equal(4, type.GetField("Evaluations").GetValue(runtime));
                Assert.Equal(3, type.GetField("Outputs").GetValue(runtime));
                engine.Context.DestroyObject(runtime);
                Assert.Throws<InvalidOperationException>(Trigger);
            }
            finally { engine.Context.Exit(); }
            component.EventGraph.Nodes.Clear();
            component.EventGraph.Connections.Clear();
            code.Generate();
            code.Save();
            Assert.Equal(source, File.ReadAllText(code.FilePath()));
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public void LogicMethodNamesHandleDuplicatesMigrateLegacyCodeAndPreserveReferencesOnRename()
    {
        var logic = new Component
        {
            ClassName = "NamedLogic", Namespace = "GraphGame",
            BaseInheritedComponent = CoreComponent.LogicComponent(), Template = new LogicComponentTemplate()
        };
        typeof(TypeD.Components.ComponentTemplate).GetProperty("Component").SetValue(logic.Template, logic);
        logic.Template.Init();
        Component State(string id, string name)
        {
            var state = CoreComponent.LogicStateComponent();
            WithID(state, id);
            state.Properties.Add(new Property { Name = "Name", Type = typeof(string), Value = name });
            logic.Children.Add(state);
            return state;
        }
        var first = State("first-id", "Idle");
        State("second-id", "Idle!");
        var condition = new EventGraphNode { Key = "$condition-first", CustomConditionName = "Ready" };
        logic.EventGraph.Nodes.Add(condition);
        logic.EventGraph.Nodes.Add(new EventGraphNode { Key = "$condition-second", CustomConditionName = "Ready!" });
        var directory = Path.Combine(Path.GetTempPath(), "TypeONamedMethods-" + Guid.NewGuid().ToString("N"));
        var project = ComponentCreationTests.MakeProject();
        typeof(Project).GetProperty(nameof(Project.Location)).SetValue(project, directory);
        var code = new LogicCode(logic);
        typeof(TypeD.Components.ComponentTemplate).GetProperty("Code").SetValue(logic.Template, code);
        typeof(TypeD.Code.Codalyzer).GetProperty("Project").SetValue(code, project);
        try
        {
            code.Init();
            code.Generate();
            code.Save();
            var source = File.ReadAllText(code.FilePath());
            Assert.Contains("private void State_Idle_Enter()", source);
            Assert.Contains("private void State_Idle2_Enter()", source);
            Assert.Contains("private bool Condition_Ready()", source);
            Assert.Contains("private bool Condition_Ready2()", source);
            source = source.Replace($"private void State_Idle_Enter(){Environment.NewLine}        {{{Environment.NewLine}        }}",
                $"private void State_Idle_Enter(){Environment.NewLine}        {{{Environment.NewLine}            State_Idle2_Enter();{Environment.NewLine}        }}")
                .Replace($"private bool Condition_Ready(){Environment.NewLine}        {{{Environment.NewLine}            return false;",
                    $"private bool Condition_Ready(){Environment.NewLine}        {{{Environment.NewLine}            return Condition_Ready2();");
            source = string.Join(Environment.NewLine, source.Split(Environment.NewLine)
                .Where(line => !line.Contains("// TypeD method:", StringComparison.Ordinal)))
                .Replace("State_Idle2", "State_secondid").Replace("State_Idle", "State_firstid")
                .Replace("Condition_Ready2", "Condition_conditionsecond").Replace("Condition_Ready", "Condition_conditionfirst");
            File.WriteAllText(code.FilePath(), source);
            code.Save();
            source = File.ReadAllText(code.FilePath());
            Assert.Contains("State_Idle2_Enter();", source);
            Assert.Contains("return Condition_Ready2();", source);
            Assert.DoesNotContain("State_firstid", source);
            Assert.DoesNotContain("Condition_conditionfirst", source);
            first.Name = "Walk";
            condition.CustomConditionName = "Can Run";
            code.Generate();
            code.Save();
            source = File.ReadAllText(code.FilePath());
            Assert.Contains("private void State_Walk_Enter()", source);
            Assert.Contains("State_Idle_Enter();", source);
            Assert.Contains("private bool Condition_CanRun()", source);
            Assert.Contains("return Condition_Ready();", source);
            Assert.DoesNotContain("State_Idle2", source);
            Assert.DoesNotContain("Condition_Ready2", source);
            code.Save();
            Assert.Equal(source, File.ReadAllText(code.FilePath()));
            var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES"))
                .Split(Path.PathSeparator).Select(path => MetadataReference.CreateFromFile(path))
                .Append(MetadataReference.CreateFromFile(typeof(Entity).Assembly.Location));
            var compilation = CSharpCompilation.Create("NamedLogic",
                new[] { source, File.ReadAllText(code.FilePathTypeD()) }.Select(text => CSharpSyntaxTree.ParseText(text)),
                references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
            using var output = new MemoryStream();
            var result = compilation.Emit(output);
            Assert.True(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
            first.Name = "Idle";
            condition.CustomConditionName = "Ready";
            code.Generate();
            code.Save();
            first.Removed = true;
            logic.EventGraph.Nodes.Remove(condition);
            code.Generate();
            code.Save();
            Assert.Contains("() => State_Idle2_Enter()", File.ReadAllText(code.FilePathTypeD()));
            Assert.Contains("ConditionRepeater(Events, Condition_Ready2)", File.ReadAllText(code.FilePathTypeD()));
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public void LogicMethodsSaveAndRenameWhenModuleAssembliesAreLoadedFromMemory()
    {
        var context = new System.Runtime.Loader.AssemblyLoadContext("LogicSave-" + Guid.NewGuid().ToString("N"), isCollectible: true);
        context.Resolving += (_, name) => Assembly.Load(name);
        var directory = Path.Combine(Path.GetTempPath(), "TypeOMemoryLogic-" + Guid.NewGuid().ToString("N"));
        try
        {
            using var runtimeStream = File.OpenRead(typeof(TypeOEngine.Typedeaf.Core.Logic).Assembly.Location);
            var runtime = context.LoadFromStream(runtimeStream);
            using var editorStream = File.OpenRead(typeof(LogicCode).Assembly.Location);
            var editor = context.LoadFromStream(editorStream);
            Assert.Empty(runtime.Location);
            Assert.Empty(editor.Location);
            Component Core(string method) => (Component)editor.GetType(typeof(CoreComponent).FullName, true)
                .GetMethod(method).Invoke(null, null);
            var logic = new Component
            {
                ClassName = "MemoryLogic", Namespace = "GraphGame",
                BaseInheritedComponent = Core(nameof(CoreComponent.LogicComponent)),
                Template = (TypeD.Components.ComponentTemplate)Activator.CreateInstance(
                    editor.GetType(typeof(LogicComponentTemplate).FullName, true))
            };
            typeof(TypeD.Components.ComponentTemplate).GetProperty("Component").SetValue(logic.Template, logic);
            logic.Template.Init();
            var state = Core(nameof(CoreComponent.LogicStateComponent));
            WithID(state, "idle");
            state.Properties.Add(new Property { Name = "Name", Type = typeof(string), Value = "Idle" });
            logic.Children.Add(state);
            var condition = new EventGraphNode { Key = "$condition-ready", CustomConditionName = "Ready" };
            logic.EventGraph.Nodes.Add(condition);
            var project = ComponentCreationTests.MakeProject();
            typeof(Project).GetProperty(nameof(Project.Location)).SetValue(project, directory);
            var code = (TypeD.Code.Codalyzer)Activator.CreateInstance(editor.GetType(typeof(LogicCode).FullName, true), logic);
            typeof(TypeD.Components.ComponentTemplate).GetProperty("Code").SetValue(logic.Template, code);
            typeof(TypeD.Code.Codalyzer).GetProperty("Project").SetValue(code, project);
            code.Init();
            code.Generate();
            code.Save();
            var source = File.ReadAllText(code.FilePath())
                .Replace("return false;", "return Condition_Ready();")
                .Replace($"private void State_Idle_Enter(){Environment.NewLine}        {{{Environment.NewLine}        }}",
                    $"private void State_Idle_Enter(){Environment.NewLine}        {{{Environment.NewLine}            State_Idle_Exit();{Environment.NewLine}        }}");
            File.WriteAllText(code.FilePath(), source);
            state.Name = "Walk";
            condition.CustomConditionName = "Can Walk";
            code.Generate();
            code.Save();
            source = File.ReadAllText(code.FilePath());
            Assert.Contains("private void State_Walk_Enter()", source);
            Assert.Contains("State_Walk_Exit();", source);
            Assert.Contains("private bool Condition_CanWalk()", source);
            Assert.Contains("return Condition_CanWalk();", source);
            Assert.DoesNotContain("State_Idle", source);
            Assert.DoesNotContain("Condition_Ready", source);
        }
        finally
        {
            context.Unload();
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void LogicUpdateSignalTriggersConditionOncePerUnpausedUpdate()
    {
        var logic = new Component
        {
            ClassName = "UpdateConditionLogic", Namespace = "GraphGame",
            BaseInheritedComponent = CoreComponent.LogicComponent(), Template = new LogicComponentTemplate()
        };
        typeof(TypeD.Components.ComponentTemplate).GetProperty("Component").SetValue(logic.Template, logic);
        logic.Template.Init();
        var state = CoreComponent.LogicStateComponent();
        WithID(state, "walk");
        logic.Children.Add(state);
        typeof(Component).GetProperty(nameof(Component.ParentComponent)).SetValue(state, logic);
        logic.EventGraph.Nodes.Add(new EventGraphNode { Key = "$condition-tick", CustomConditionName = "Can walk" });
        logic.EventGraph.Connections.AddRange(new[]
        {
            new EventConnection { Source = "", Signal = "OnUpdated", EventType = typeof(TypeOEvent).FullName,
                Target = "$condition-tick", Input = "Trigger" },
            new EventConnection { Source = "$condition-tick", Signal = "BecameTrue", EventType = typeof(TypeOEvent).FullName,
                Target = "walk", Input = "$state:Toggle:walk" }
        });
        var directory = Path.Combine(Path.GetTempPath(), "TypeOUpdateCondition-" + Guid.NewGuid().ToString("N"));
        var project = ComponentCreationTests.MakeProject();
        typeof(Project).GetProperty(nameof(Project.Location)).SetValue(project, directory);
        var code = new LogicCode(logic);
        typeof(TypeD.Code.Codalyzer).GetProperty("Project").SetValue(code, project);
        try
        {
            code.Init();
            code.Generate();
            code.Save();
            var userCode = File.ReadAllText(code.FilePath()).Replace("return false;", "return ConditionValue;");
            var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES"))
                .Split(Path.PathSeparator).Select(path => MetadataReference.CreateFromFile(path))
                .Append(MetadataReference.CreateFromFile(typeof(Entity).Assembly.Location));
            var compilation = CSharpCompilation.Create("UpdateCondition" + Guid.NewGuid().ToString("N"),
                new[] { userCode, File.ReadAllText(code.FilePathTypeD()),
                    "namespace GraphGame { partial class UpdateConditionLogic { public bool ConditionValue; } }" }
                    .Select(source => CSharpSyntaxTree.ParseText(source)), references,
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
            using var output = new MemoryStream();
            var result = compilation.Emit(output);
            Assert.True(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
            var type = Assembly.Load(output.ToArray()).GetType("GraphGame.UpdateConditionLogic", true);
            var engine = (TypeO)TypeO.Create<EventSystemTests.EventGame>("Logic update event");
            engine.Start();
            try
            {
                var scene = ((EventSystemTests.EventGame)engine.Context.Game).Scene;
                var parent = scene.Entities.Create<EventSystemTests.Node>("parent");
                var runtime = parent.Logics.Create(type, "logic");
                var updates = 0;
                runtime.OnUpdated.Subscribe(e => { Assert.Same(runtime, e.Sender); updates++; });
                void Update() => scene.UpdateLoop.Update(0.1);
                Update();
                Update();
                Assert.Equal(1, updates);
                Assert.False(runtime.IsStateActive("walk"));
                type.GetField("ConditionValue").SetValue(runtime, true);
                Update();
                Assert.Equal(2, updates);
                Assert.True(runtime.IsStateActive("walk"));
                Update();
                Assert.Equal(3, updates);
                Assert.False(runtime.IsStateActive("walk"));
                runtime.Pause = true;
                Update();
                Assert.Equal(3, updates);
                Assert.False(runtime.IsStateActive("walk"));
                runtime.Pause = false;
                Update();
                Assert.Equal(4, updates);
                Assert.True(runtime.IsStateActive("walk"));
            }
            finally { engine.Context.Exit(); }
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true); }
    }

    [Fact]
    public void PausingDuringStateUpdateStopsLaterStatesInTheSameFrame()
    {
        var engine = (TypeO)TypeO.Create<EventSystemTests.EventGame>("State pause");
        engine.Start();
        try
        {
            var scene = ((EventSystemTests.EventGame)engine.Context.Game).Scene;
            var parent = scene.Entities.Create<EventSystemTests.Node>("parent");
            var logic = parent.Logics.Create<PauseDuringStateUpdateLogic>();
            scene.UpdateLoop.Update(0.1);
            scene.UpdateLoop.Update(0.1);
            Assert.True(logic.Pause);
            Assert.Equal(0, logic.SecondUpdates);
        }
        finally { engine.Context.Exit(); }
    }

    public sealed class PauseDuringStateUpdateLogic : TypeOEngine.Typedeaf.Core.Logic
    {
        public int SecondUpdates { get; private set; }

        protected override void Initialize()
        {
            DefineState("first", true, () => { }, _ => Pause = true, () => { });
            DefineState("second", true, () => { }, _ => SecondUpdates++, () => { });
        }

        protected override void Cleanup() { }
        public override void Update(double dt) { }
    }

    [Fact]
    public void GeneratedEventRepeatersForwardAndGateEventsPerFrame()
    {
        var owner = Definition("RepeaterOwner", runtimeBase: typeof(RepeaterGraphEntity));
        var repeaters = new[]
        {
            new EventGraphNode { Key = "$repeater-pass", Repeater = EventRepeaterKind.PassThrough },
            new EventGraphNode { Key = "$repeater-and", Repeater = EventRepeaterKind.And },
            new EventGraphNode { Key = "$repeater-or", Repeater = EventRepeaterKind.Or }
        };
        owner.EventGraph.Nodes.AddRange(repeaters);
        var ping = typeof(EventSystemTests.Ping).FullName;
        owner.EventGraph.Connections.AddRange(new[]
        {
            new EventConnection { Source = "", Signal = "Pulse", Target = "$repeater-pass", Input = "In", EventType = ping },
            new EventConnection { Source = "$repeater-pass", Signal = "Output", Target = "", Input = "Pass", EventType = ping },
            new EventConnection { Source = "", Signal = "Pulse", Target = "$repeater-and", Input = "A", EventType = ping },
            new EventConnection { Source = "", Signal = "OtherPulse", Target = "$repeater-and", Input = "B", EventType = ping },
            new EventConnection { Source = "$repeater-and", Signal = "Output", Target = "", Input = "And", EventType = ping },
            new EventConnection { Source = "", Signal = "Pulse", Target = "$repeater-or", Input = "A", EventType = ping },
            new EventConnection { Source = "", Signal = "OtherPulse", Target = "$repeater-or", Input = "B", EventType = ping },
            new EventConnection { Source = "$repeater-or", Signal = "Output", Target = "", Input = "Or", EventType = ping }
        });

        var (user, generated) = new TestCode(owner).Output();
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES"))
            .Split(Path.PathSeparator).Select(path => MetadataReference.CreateFromFile(path))
            .Append(MetadataReference.CreateFromFile(typeof(Entity).Assembly.Location))
            .Append(MetadataReference.CreateFromFile(typeof(RepeaterGraphEntity).Assembly.Location));
        var compilation = CSharpCompilation.Create("RepeaterGraph" + Guid.NewGuid().ToString("N"),
            new[] { user, generated }.Select(source => CSharpSyntaxTree.ParseText(source)), references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var output = new MemoryStream();
        var result = compilation.Emit(output);
        Assert.True(result.Success, string.Join(Environment.NewLine, result.Diagnostics));

        var type = Assembly.Load(output.ToArray()).GetType("GraphGame.RepeaterOwner", true);
        var engine = (TypeO)TypeO.Create<EventSystemTests.EventGame>("Repeater graph codegen");
        engine.Start();
        try
        {
            var scene = ((EventSystemTests.EventGame)engine.Context.Game).Scene;
            var parent = scene.Entities.Create<EventSystemTests.Node>("parent");
            var instance = (RepeaterGraphEntity)parent.Entities.Create(type, "owner");

            instance.Pulse.Emit(new EventSystemTests.Ping());
            instance.OtherPulse.Emit(new EventSystemTests.Ping());
            Assert.Equal(1, instance.PassCalls);
            Assert.Equal(1, instance.AndCalls);
            Assert.Equal(1, instance.OrCalls);

            engine.Context.Events.DispatchQueued();
            instance.Pulse.Emit(new EventSystemTests.Ping());
            engine.Context.Events.DispatchQueued();
            instance.OtherPulse.Emit(new EventSystemTests.Ping());
            Assert.Equal(1, instance.AndCalls);
            instance.Pulse.Emit(new EventSystemTests.Ping());
            Assert.Equal(2, instance.AndCalls);
            Assert.Equal(3, instance.PassCalls);
            Assert.Equal(3, instance.OrCalls);
        }
        finally { engine.Context.Exit(); }
    }

    [Fact]
    public void MixedRepeaterInputsGenerateTypedAndBaseOutputs()
    {
        var owner = Definition("MixedRepeaterOwner", runtimeBase: typeof(MixedRepeaterGraphEntity));
        owner.EventGraph.Nodes.AddRange(new[]
        {
            new EventGraphNode { Key = "$pass", Repeater = EventRepeaterKind.PassThrough, RepeaterOutput = "In" },
            new EventGraphNode { Key = "$and", Repeater = EventRepeaterKind.And, RepeaterOutput = "A" },
            new EventGraphNode { Key = "$or", Repeater = EventRepeaterKind.Or, RepeaterOutput = "A" },
            new EventGraphNode { Key = "$basic", Repeater = EventRepeaterKind.PassThrough, RepeaterOutput = "TypeOEvent" },
            new EventGraphNode { Key = "$legacy", Repeater = EventRepeaterKind.And }
        });
        var ping = typeof(EventSystemTests.Ping).FullName;
        var generic = typeof(GenericGraphEvent<int>).FullName;
        var basic = typeof(TypeOEvent).FullName;
        owner.EventGraph.Connections.AddRange(new[]
        {
            new EventConnection { Source = "", Signal = "Pulse", Target = "$pass", Input = "In", EventType = ping },
            new EventConnection { Source = "", Signal = "GenericPulse", Target = "$pass", Input = "In", EventType = generic },
            new EventConnection { Source = "$pass", Signal = "Output", Target = "", Input = "CapturePass", EventType = basic },
            new EventConnection { Source = "", Signal = "Pulse", Target = "$and", Input = "A", EventType = ping },
            new EventConnection { Source = "", Signal = "GenericPulse", Target = "$and", Input = "B", EventType = generic },
            new EventConnection { Source = "$and", Signal = "Output", Target = "", Input = "CaptureAnd", EventType = ping },
            new EventConnection { Source = "", Signal = "Pulse", Target = "$or", Input = "A", EventType = ping },
            new EventConnection { Source = "", Signal = "GenericPulse", Target = "$or", Input = "B", EventType = generic },
            new EventConnection { Source = "$or", Signal = "Output", Target = "", Input = "CaptureOr", EventType = basic },
            new EventConnection { Source = "", Signal = "Pulse", Target = "$basic", Input = "In", EventType = ping },
            new EventConnection { Source = "$basic", Signal = "Output", Target = "", Input = "CaptureBasic", EventType = basic },
            new EventConnection { Source = "", Signal = "Pulse", Target = "$legacy", Input = "A", EventType = ping },
            new EventConnection { Source = "", Signal = "GenericPulse", Target = "$legacy", Input = "B", EventType = generic },
            new EventConnection { Source = "$legacy", Signal = "Output", Target = "", Input = "CaptureLegacy", EventType = basic }
        });
        var (user, generated) = new TestCode(owner).Output();
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES"))
            .Split(Path.PathSeparator).Select(path => MetadataReference.CreateFromFile(path))
            .Append(MetadataReference.CreateFromFile(typeof(Entity).Assembly.Location))
            .Append(MetadataReference.CreateFromFile(typeof(MixedRepeaterGraphEntity).Assembly.Location));
        var compilation = CSharpCompilation.Create("MixedRepeaterGraph" + Guid.NewGuid().ToString("N"),
            new[] { user, generated }.Select(source => CSharpSyntaxTree.ParseText(source)), references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var output = new MemoryStream();
        var result = compilation.Emit(output);
        Assert.True(result.Success, string.Join(Environment.NewLine, result.Diagnostics));

        var type = Assembly.Load(output.ToArray()).GetType("GraphGame.MixedRepeaterOwner", true);
        var engine = (TypeO)TypeO.Create<EventSystemTests.EventGame>("Mixed repeater graph");
        engine.Start();
        try
        {
            var scene = ((EventSystemTests.EventGame)engine.Context.Game).Scene;
            var parent = scene.Entities.Create<EventSystemTests.Node>("parent");
            var instance = (MixedRepeaterGraphEntity)parent.Entities.Create(type, "owner");
            var first = new EventSystemTests.Ping();
            var latest = new EventSystemTests.Ping();
            var other = new GenericGraphEvent<int>();
            instance.Pulse.Emit(first);
            instance.Pulse.Emit(latest);
            instance.GenericPulse.Emit(other);
            Assert.Equal(new TypeOEvent[] { first, latest, other }, instance.PassEvents);
            Assert.Same(latest, Assert.Single(instance.AndEvents));
            Assert.Same(first, Assert.Single(instance.OrEvents));
            Assert.Same(other, Assert.Single(instance.LegacyEvents));
            Assert.All(instance.BasicEvents, evt => Assert.IsType<TypeOEvent>(evt));
            Assert.Equal(2, instance.BasicEvents.Count);

            engine.Context.Events.DispatchQueued();
            instance.GenericPulse.Emit(new GenericGraphEvent<int>());
            Assert.IsType<TypeOEvent>(instance.OrEvents.Last());
            Assert.Equal(2, instance.OrEvents.Count);
            instance.Pulse.Emit(new EventSystemTests.Ping());
            Assert.Equal(2, instance.OrEvents.Count);
            Assert.Equal(2, instance.AndEvents.Count);

            engine.Context.Events.DispatchQueued();
            instance.GenericPulse.Emit(new GenericGraphEvent<int>());
            engine.Context.Events.DispatchQueued();
            instance.Pulse.Emit(new EventSystemTests.Ping());
            Assert.Equal(2, instance.AndEvents.Count);

            var selectedB = new EventRepeater<GenericGraphEvent<int>>(instance.Events, EventRepeaterMode.And, "B");
            var selectedEvents = new List<GenericGraphEvent<int>>();
            selectedB.Repeated += selectedEvents.Add;
            var earlierB = new GenericGraphEvent<int>();
            var latestB = new GenericGraphEvent<int>();
            selectedB.AcceptEvent("B", earlierB);
            selectedB.AcceptEvent("B", latestB);
            selectedB.AcceptEvent("A", new EventSystemTests.Ping());
            Assert.Same(latestB, Assert.Single(selectedEvents));

            var legacy = new EventRepeater<EventSystemTests.Ping>(instance.Events, EventRepeaterMode.PassThrough);
            EventSystemTests.Ping legacyOutput = null;
            legacy.Repeated += evt => legacyOutput = evt;
            legacy.Accept("In", first);
            Assert.Same(first, legacyOutput);
            Assert.Throws<ArgumentException>(() =>
                new EventRepeater<TypeOEvent>(instance.Events, EventRepeaterMode.PassThrough, "B"));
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
            var target = source.GetData<SignalGraphData>();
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
    public Task CanvasConnectionsSupportUndoRedoAndDetachHooks(bool navigateCamera)
        => RunCanvasConnections(navigateCamera, false);

    [Fact]
    public Task GeneratedHandlerRowsSupportMultipleConnectionsAndUndo()
        => RunCanvasConnections(false, true);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task EventGroupsOrganizeNodesAndSupportUndo(bool zoom)
        => RunCanvasConnections(zoom, false, true);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task CollapsedGroupsPreserveNodesAndExternalConnections(bool zoom)
        => RunCanvasConnections(zoom, false, true, true);

    [Fact]
    public Task EventGroupsCanBeNestedAndMoveAsAUnit()
        => RunCanvasConnections(false, false, true, false, true);

    [Fact]
    public Task GroupContentLockBlocksLayoutButAllowsConnectionsAndGroupMovement()
        => RunCanvasConnections(false, false, true, lockOnly: true);

    [Fact]
    public Task NestedGroupNodeResizeRespectsAllAncestorBounds()
        => RunCanvasConnections(false, false, true, nestedResizeOnly: true);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task NestedGroupResizeRespectsParentBounds(bool zoom)
        => RunCanvasConnections(zoom, false, true, groupResizeOnly: true);

    [Fact]
    public Task ServiceSignalAliasesPersistAndSupportUndoRedo()
        => RunCanvasConnections(false, false, aliasOnly: true);

    [Fact]
    public Task LogicNodesDoNotAutomaticallyExposeStateInputs()
        => RunCanvasConnections(false, false, stateOnly: true);

    [Fact]
    public Task ConditionRepeaterCanBeAddedNamedConnectedAndUndone()
        => RunCanvasConnections(false, false, conditionOnly: true);

    [Fact]
    public Task NodeContextMenuAuthorsReusableHandlersAndEmittersWithUndo()
        => RunCanvasConnections(false, false, eventAuthoringOnly: true);

    private async Task RunCanvasConnections(bool navigateCamera, bool handlerRowsOnly, bool groupsOnly = false,
        bool collapseOnly = false, bool nestedGroupsOnly = false, bool lockOnly = false, bool nestedResizeOnly = false,
        bool groupResizeOnly = false, bool aliasOnly = false, bool stateOnly = false, bool conditionOnly = false,
        bool eventAuthoringOnly = false)
    {
        await AvaloniaTestSession.Run(() =>
        {
            var project = ComponentCreationTests.MakeProject();
            var root = Definition("Root", scene: true, runtimeBase: typeof(SignalGraphScene));
            if (conditionOnly)
            {
                root = new Component
                {
                    ClassName = "ConditionLogic", Namespace = "GraphGame",
                    BaseInheritedComponent = CoreComponent.LogicComponent(), Template = new LogicComponentTemplate()
                };
                typeof(TypeD.Components.ComponentTemplate).GetProperty("Component").SetValue(root.Template, root);
                root.Template.Init();
                var state = CoreComponent.LogicStateComponent();
                WithID(state, "walk");
                root.Children.Add(state);
                typeof(Component).GetProperty(nameof(Component.ParentComponent)).SetValue(state, root);
                root.EventGraph.Nodes.Add(new EventGraphNode { Key = "walk", X = 600, Y = 280 });
            }
            var child = Definition("Child", runtimeBase: typeof(SignalGraphEntity));
            var eventDefinition = eventAuthoringOnly ? Definition("Child", runtimeBase: typeof(SignalGraphEntity)) : null;
            WithID(child, "child");
            child.Properties.Add(new Property { Name = "Name", Type = typeof(string), Value = "Player" });
            root.Children.Add(child);
            typeof(Component).GetProperty(nameof(Component.ParentComponent)).SetValue(child, root);
            Component secondEventInstance = null;
            if (eventAuthoringOnly)
            {
                secondEventInstance = Definition("Child", runtimeBase: typeof(SignalGraphEntity));
                WithID(secondEventInstance, "secondChild");
                root.Children.Add(secondEventInstance);
                typeof(Component).GetProperty(nameof(Component.ParentComponent)).SetValue(secondEventInstance, root);
            }
            var nested = Definition("Nested");
            WithID(nested, "nested");
            child.Children.Add(nested);
            typeof(Component).GetProperty(nameof(Component.ParentComponent)).SetValue(nested, child);
            Component aliasGame = null;
            if (stateOnly)
            {
                var logic = new Component
                {
                    ClassName = nameof(SignalGraphLogic), Namespace = typeof(SignalGraphLogic).Namespace,
                    BaseInheritedComponent = CoreComponent.LogicComponent(), Template = new LogicComponentTemplate()
                };
                WithID(logic, "stateLogic");
                var state = CoreComponent.LogicStateComponent();
                WithID(state, "walk");
                state.Properties.Add(new Property { Name = "Name", Type = typeof(string), Value = "Walk" });
                state.Public = true;
                logic.Children.Add(state);
                root.Children.Add(logic);
                typeof(Component).GetProperty(nameof(Component.ParentComponent)).SetValue(logic, root);
                typeof(Component).GetProperty(nameof(Component.ParentComponent)).SetValue(state, logic);
                root.EventGraph.Nodes.Add(new EventGraphNode { Key = "stateLogic", X = 600, Y = 280 });
            }
            if (aliasOnly)
            {
                var service = Definition("AliasNode", runtimeBase: typeof(SignalGraphEntity));
                service.Template = new AliasTestTemplate();
                WithID(service, "service");
                root.Children.Add(service);
                typeof(Component).GetProperty(nameof(Component.ParentComponent)).SetValue(service, root);
                aliasGame = CoreComponent.GameComponent();
                aliasGame.Children.Add(service);
                root.EventGraph.Nodes.Add(new EventGraphNode
                {
                    Key = "service", X = 30, Y = 280,
                    SignalAliases = new() { ["OtherPulse:" + typeof(EventSystemTests.Ping).FullName] = "Fire" }
                });
            }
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
                if (method.Name == "Load" && eventAuthoringOnly && Equals(args[1], child.FullName)) return eventDefinition;
                if (method.Name == "GetBaseTypeComponents") return new List<Component>();
                if (method.Name == "ListAll") return aliasGame == null ? new List<Component>() : new List<Component> { aliasGame };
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
            using var panel = new GraphPanel(project, resources);
            var graphToolbar = panel.CreateToolbarControl();
            Application.Current.Styles.Add(new Avalonia.Themes.Fluent.FluentTheme());
            var layout = new DockPanel();
            DockPanel.SetDock(graphToolbar, Avalonia.Controls.Dock.Top);
            layout.Children.Add(graphToolbar);
            layout.Children.Add(panel);
            var window = new Window { Width = 1300, Height = 800, Content = layout };
            window.Show();
            window.UpdateLayout();
            try
            {
                var canvas = panel.FindControl<Canvas>("GraphCanvas");
                var viewport = panel.FindControl<Border>("GraphViewport");
                if (eventAuthoringOnly)
                {
                    Border EventBox(string key) => canvas.Children.OfType<Border>().Single(box => Equals(box.Tag, key));
                    Window OpenDialog(bool emitter)
                    {
                        expectedMenuComponent = child;
                        var header = EventBox("child").GetVisualDescendants().OfType<Border>()
                            .Single(border => border.ContextMenu != null);
                        var menu = header.ContextMenu;
                        window.UpdateLayout();
                        Control source = emitter ? EventBox("child").GetVisualDescendants().OfType<TextBlock>()
                            .Single(block => block.Text == "> New Handle") : header;
                        var point = source.TranslatePoint(new Point(10, 10), window).Value;
                        window.MouseMove(point, RawInputModifiers.None);
                        window.MouseDown(point, MouseButton.Right, RawInputModifiers.None);
                        window.MouseUp(point, MouseButton.Right, RawInputModifiers.None);
                        Assert.True(menu.IsOpen);
                        var item = Assert.Single(menu.Items.OfType<MenuItem>(), item =>
                            Equals(item.Header, emitter ? "Add event emitter..." : "Add event handler..."));
                        Assert.True(item.IsEnabled);
                        item.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
                        menu.Close();
                        var opened = Assert.Single(window.OwnedWindows);
                        opened.UpdateLayout();
                        return opened;
                    }
                    T EventControl<T>(Window dialog, string controlName) where T : Control =>
                        dialog.GetVisualDescendants().OfType<T>().Single(control => control.Name == controlName);
                    var dialog = OpenDialog(false);
                    var types = EventControl<ListBox>(dialog, "EventPayloadTypes");
                    var name = EventControl<TextBox>(dialog, "EventMemberName");
                    var add = EventControl<Button>(dialog, "AddEventMember");
                    var ping = typeof(EventSystemTests.Ping).FullName;
                    Assert.Contains(typeof(TypeOEvent).FullName, types.Items.Cast<string>());
                    types.SelectedItem = ping;
                    name.Text = "bad name";
                    add.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                    Assert.True(dialog.IsVisible);
                    Assert.Empty(eventDefinition.EventGraph.Inputs);
                    name.Text = "AcceptPing";
                    add.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                    Assert.False(dialog.IsVisible);
                    Assert.Equal("AcceptPing", Assert.Single(eventDefinition.EventGraph.Inputs).Name);
                    Assert.Equal("AcceptPing", Assert.Single(child.EventGraph.Inputs).Name);
                    Assert.Equal("AcceptPing", Assert.Single(secondEventInstance.EventGraph.Inputs).Name);
                    window.UpdateLayout();
                    Assert.Contains(EventBox("child").GetVisualDescendants().OfType<TextBlock>(),
                        block => block.Text == "> AcceptPing : Ping");
                    dialog = OpenDialog(true);
                    EventControl<TextBox>(dialog, "EventTypeSearch").Text = "EventSystemTests";
                    Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                    types = EventControl<ListBox>(dialog, "EventPayloadTypes");
                    Assert.All(types.Items.Cast<string>(), type => Assert.Contains("EventSystemTests", type));
                    types.SelectedItem = ping;
                    EventControl<TextBox>(dialog, "EventMemberName").Text = "SendPing";
                    EventControl<Button>(dialog, "AddEventMember")
                        .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                    Assert.False(dialog.IsVisible);
                    Assert.Equal("SendPing", Assert.Single(eventDefinition.EventGraph.Emitters).Name);
                    Assert.Equal("SendPing", Assert.Single(secondEventInstance.EventGraph.Emitters).Name);
                    Assert.True(history.Undo());
                    Assert.Empty(eventDefinition.EventGraph.Emitters);
                    Assert.Empty(child.EventGraph.Emitters);
                    Assert.True(history.Redo());
                    Assert.Single(child.EventGraph.Emitters);
                    window.UpdateLayout();
                    var authoredOutput = EventBox("child").GetVisualDescendants().OfType<TextBlock>()
                        .Single(block => Equals(block.Tag, "SendPing"));
                    var authoredInput = EventBox("secondChild").GetVisualDescendants().OfType<TextBlock>()
                        .Single(block => block.Text == "> AcceptPing : Ping");
                    var from = authoredOutput.TranslatePoint(new Point(authoredOutput.Bounds.Width - 2, 14), window).Value;
                    var to = authoredInput.TranslatePoint(new Point(2, 14), window).Value;
                    window.MouseDown(from, MouseButton.Left, RawInputModifiers.None);
                    window.MouseMove(to, RawInputModifiers.LeftMouseButton);
                    window.MouseUp(to, MouseButton.Left, RawInputModifiers.None);
                    Assert.Contains(root.EventGraph.Connections, edge => edge.Source == "child" && edge.Signal == "SendPing" &&
                        edge.Target == "secondChild" && edge.Input == "AcceptPing");
                    Assert.True(saves >= 4);
                    Assert.True(codeGenerations >= 4);
                    var addCondition = graphToolbar.Children.OfType<Button>().Single(button => button.Name == "AddConditionRepeaterButton");
                    Assert.True(addCondition.IsEnabled);
                    Assert.Equal("Add condition repeater", ToolTip.GetTip(addCondition));
                    addCondition.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                    var condition = Assert.Single(root.EventGraph.Nodes, node => node.CustomConditionName != null);
                    Assert.Contains(EventBox(condition.Key).GetVisualDescendants().OfType<TextBlock>(),
                        block => block.Text == "Condition repeater");
                    Assert.True(history.Undo());
                    Assert.DoesNotContain(root.EventGraph.Nodes, node => node.CustomConditionName != null);
                    return;
                }
                if (conditionOnly)
                {
                    var add = graphToolbar.Children.OfType<Button>().Single(button => button.Name == "AddConditionRepeaterButton");
                    Assert.True(add.IsEnabled);
                    add.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                    var node = Assert.Single(root.EventGraph.Nodes, item => item.CustomConditionName != null);
                    var key = node.Key;
                    Border ConditionBox() => canvas.Children.OfType<Border>().Single(box => Equals(box.Tag, key));
                    var name = ConditionBox().GetVisualDescendants().OfType<TextBox>().Single();
                    Assert.True(name.Focus());
                    name.Text = "Can walk";
                    Assert.True(add.Focus());
                    Assert.Equal("Can walk", root.EventGraph.GetNode(key).CustomConditionName);
                    Assert.True(history.Undo());
                    Assert.Equal("Condition", root.EventGraph.GetNode(key).CustomConditionName);
                    Assert.True(history.Redo());
                    Assert.Equal("Can walk", root.EventGraph.GetNode(key).CustomConditionName);
                    root.EventGraph.GetNode(key).X = 30;
                    root.EventGraph.GetNode(key).Y = 400;
                    hooks.Shoot(new PropertyChangedHook { Component = root, Property = new Property { Name = "Name" } });
                    window.UpdateLayout();
                    var conditionOutput = ConditionBox().GetVisualDescendants().OfType<TextBlock>().Single(block => Equals(block.Tag, "BecameTrue"));
                    var stateBox = canvas.Children.OfType<Border>().Single(box => Equals(box.Tag, "walk"));
                    var stateInput = stateBox.GetVisualDescendants().OfType<TextBlock>().Single(block => block.Text == "> Activate");
                    var from = conditionOutput.TranslatePoint(new Point(conditionOutput.Bounds.Width - 2, 14), window).Value;
                    var to = stateInput.TranslatePoint(new Point(2, 14), window).Value;
                    window.MouseDown(from, MouseButton.Left, RawInputModifiers.None);
                    window.MouseMove(to, RawInputModifiers.LeftMouseButton);
                    window.MouseUp(to, MouseButton.Left, RawInputModifiers.None);
                    Assert.Contains(root.EventGraph.Connections, edge => edge.Source == key && edge.Target == "walk"
                        && edge.Input == "$state:Activate:walk");
                    Assert.True(history.Undo());
                    Assert.Empty(root.EventGraph.Connections);
                    Assert.True(history.Redo());
                    Assert.Single(root.EventGraph.Connections);
                    window.UpdateLayout();
                    var rootBox = canvas.Children.OfType<Border>().Single(box => Equals(box.Tag, ""));
                    var triggerSource = rootBox.GetVisualDescendants().OfType<TextBlock>().Single(block => Equals(block.Tag, "OnUpdated"));
                    var conditionInput = ConditionBox().GetVisualDescendants().OfType<TextBlock>()
                        .Single(block => block.Text == "> Trigger : TypeOEvent");
                    from = triggerSource.TranslatePoint(new Point(triggerSource.Bounds.Width - 2, 14), window).Value;
                    to = conditionInput.TranslatePoint(new Point(2, 14), window).Value;
                    window.MouseDown(from, MouseButton.Left, RawInputModifiers.None);
                    window.MouseMove(to, RawInputModifiers.LeftMouseButton);
                    window.MouseUp(to, MouseButton.Left, RawInputModifiers.None);
                    Assert.Contains(root.EventGraph.Connections, edge => edge.Source == "" && edge.Signal == "OnUpdated"
                        && edge.Target == key && edge.Input == "Trigger");
                    var conditionHeader = ConditionBox().GetVisualDescendants().OfType<Border>().Single(border => border.ContextMenu != null);
                    var remove = conditionHeader.ContextMenu.Items.OfType<MenuItem>().Single(item => Equals(item.Header, "Delete condition repeater"));
                    remove.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
                    Assert.Null(root.EventGraph.GetNode(key));
                    Assert.Empty(root.EventGraph.Connections);
                    Assert.True(history.Undo());
                    Assert.Equal("Can walk", root.EventGraph.GetNode(key).CustomConditionName);
                    Assert.Equal(2, root.EventGraph.Connections.Count);
                    return;
                }
                if (stateOnly)
                {
                    var logicBox = canvas.Children.OfType<Border>().Single(box => Equals(box.Tag, "stateLogic"));
                    var stateLabels = logicBox.GetVisualDescendants().OfType<TextBlock>().Select(block => block.Text).ToList();
                    Assert.DoesNotContain("> Activate Walk", stateLabels);
                    Assert.DoesNotContain("> Deactivate Walk", stateLabels);
                    Assert.DoesNotContain("> Toggle Walk", stateLabels);
                    Assert.Empty(root.EventGraph.Connections);
                    return;
                }
                if (aliasOnly)
                {
                    var key = "Pulse:" + typeof(EventSystemTests.Ping).FullName;
                    var otherKey = "OtherPulse:" + typeof(EventSystemTests.Ping).FullName;
                    Button AliasSelector(string signal) => panel.GetVisualDescendants().OfType<Button>()
                        .Single(editor => Equals(editor.Tag, "AddAlias:" + signal));
                    Flyout AliasFlyout(string signal) => (Flyout)Avalonia.Controls.Primitives.FlyoutBase.GetAttachedFlyout(AliasSelector(signal));
                    ListBox AliasChoices(string signal) => ((StackPanel)AliasFlyout(signal).Content).Children.OfType<ListBox>().Single();
                    TextBox AliasSearch(string signal) => ((StackPanel)AliasFlyout(signal).Content).Children.OfType<TextBox>().Single();
                    Button AliasAction(string signal, string tag) => ((StackPanel)AliasFlyout(signal).Content)
                        .Children.OfType<StackPanel>().Single().Children.OfType<Button>()
                        .Single(button => Equals(button.Tag, tag + ":" + signal));
                    void Click(Control control)
                    {
                        window.UpdateLayout();
                        var point = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window).Value;
                        window.MouseDown(point, MouseButton.Left, RawInputModifiers.None);
                        window.MouseUp(point, MouseButton.Left, RawInputModifiers.None);
                    }
                    var selector = AliasSelector("Pulse");
                    var icon = Assert.IsType<PathIcon>(selector.Content);
                    var iconCenter = icon.TranslatePoint(new Point(icon.Bounds.Width / 2, icon.Bounds.Height / 2), selector).Value;
                    Assert.Equal(selector.Bounds.Width / 2, iconCenter.X, 3);
                    Assert.Equal(selector.Bounds.Height / 2, iconCenter.Y, 3);
                    var selectorPoint = selector.TranslatePoint(new Point(selector.Bounds.Width / 2, selector.Bounds.Height / 2), window).Value;
                    window.MouseDown(selectorPoint, MouseButton.Left, RawInputModifiers.None);
                    window.MouseUp(selectorPoint, MouseButton.Left, RawInputModifiers.None);
                    Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                    var flyout = AliasFlyout("Pulse");
                    Assert.True(flyout.IsOpen);
                    var port = canvas.Children.OfType<Border>().Single(box => Equals(box.Tag, "service"))
                        .GetVisualDescendants().OfType<TextBlock>().Single(item => Equals(item.Tag, "Pulse"));
                    Assert.True(port.IsEffectivelyVisible);
                    Assert.True(selector.IsEffectivelyVisible);
                    window.KeyTextInput("jum");
                    Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                    Assert.Equal("jum", AliasSearch("Pulse").Text);
                    Assert.Equal(new[] { "Jump" }, AliasChoices("Pulse").ItemsSource.Cast<string>());
                    Assert.False(AliasAction("Pulse", "ConfirmAlias").IsEnabled);
                    AliasSearch("Pulse").Text = "not found";
                    Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                    Assert.Empty(AliasChoices("Pulse").ItemsSource.Cast<string>());
                    Assert.True(((StackPanel)flyout.Content).Children.OfType<TextBlock>()
                        .Single(text => text.Text == "No matching aliases.").IsVisible);
                    Click(AliasAction("Pulse", "CancelAlias"));
                    Assert.False(flyout.IsOpen);
                    Assert.Null(root.EventGraph.GetNode("service").SignalAliasPorts);
                    void AddAlias(string signal, string alias)
                    {
                        AliasSelector(signal).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                        Assert.True(AliasFlyout(signal).IsOpen);
                        window.KeyTextInput(alias);
                        Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                        var list = AliasChoices(signal);
                        Assert.Equal(new[] { alias }, list.ItemsSource.Cast<string>());
                        window.UpdateLayout();
                        Click((Control)list.ContainerFromIndex(0));
                        Assert.Equal(alias, list.SelectedItem);
                        var confirm = AliasAction(signal, "ConfirmAlias");
                        Assert.True(confirm.IsEnabled);
                        Click(confirm);
                        Assert.False(AliasFlyout(signal).IsOpen);
                    }
                    AddAlias("Pulse", "Jump");
                    Assert.Equal(new[] { "Jump" }, root.EventGraph.GetNode("service").SignalAliasPorts[key]);
                    Assert.True(AliasSelector("Pulse").IsEnabled);
                    root.ReadOnly = true;
                    hooks.Shoot(new PropertyChangedHook { Component = root.Children.Single(item => item.ID == "service") });
                    Assert.False(AliasSelector("Pulse").IsEnabled);
                    root.ReadOnly = false;
                    hooks.Shoot(new PropertyChangedHook { Component = root.Children.Single(item => item.ID == "service") });
                    Assert.Equal(new[] { "Fire" }, AliasChoices("Pulse").ItemsSource.Cast<string>());
                    AddAlias("Pulse", "Fire");
                    Assert.False(AliasSelector("Pulse").IsEnabled);
                    Assert.Equal(new[] { "Jump" }, AliasChoices("OtherPulse").ItemsSource.Cast<string>());
                    AddAlias("OtherPulse", "Jump");
                    Assert.Equal(new[] { "Jump", "Fire" }, root.EventGraph.GetNode("service").SignalAliasPorts[key]);
                    Assert.Equal(new[] { "Jump" }, root.EventGraph.GetNode("service").SignalAliasPorts[otherKey]);
                    var copy = new EventGraph(root.EventGraph);
                    var json = System.Text.Json.JsonSerializer.Serialize(copy);
                    var restored = System.Text.Json.JsonSerializer.Deserialize<EventGraph>(json);
                    Assert.Equal(new[] { "Jump", "Fire" }, restored.GetNode("service").SignalAliasPorts[key]);
                    copy.GetNode("service").SignalAliasPorts[key][0] = "Other";
                    Assert.Equal("Jump", root.EventGraph.GetNode("service").SignalAliasPorts[key][0]);
                    Assert.True(history.Undo());
                    Assert.False(root.EventGraph.GetNode("service").SignalAliasPorts.ContainsKey(otherKey));
                    Assert.True(history.Undo());
                    Assert.Equal(new[] { "Jump" }, root.EventGraph.GetNode("service").SignalAliasPorts[key]);
                    Assert.True(history.Redo());
                    Assert.True(history.Redo());
                    Assert.Equal(new[] { "Jump", "Fire" }, root.EventGraph.GetNode("service").SignalAliasPorts[key]);
                    foreach (var alias in new[] { "", "Jump", "Fire" })
                    {
                        window.UpdateLayout();
                        var tag = "Pulse" + (alias.Length == 0 ? "" : ":" + alias);
                        var serviceBox = canvas.Children.OfType<Border>().Single(box => Equals(box.Tag, "service"));
                        var outputPort = serviceBox.GetVisualDescendants().OfType<TextBlock>().Single(port => Equals(port.Tag, tag));
                        var rootBox = canvas.Children.OfType<Border>().Single(box => Equals(box.Tag, ""));
                        var inputPort = rootBox.GetVisualDescendants().OfType<TextBlock>().Single(port => port.Text == "> New Handle");
                        var from = outputPort.TranslatePoint(new Point(outputPort.Bounds.Width - 2, 14), window).Value;
                        var to = inputPort.TranslatePoint(new Point(2, 14), window).Value;
                        window.MouseDown(from, MouseButton.Left, RawInputModifiers.None);
                        window.MouseMove(to, RawInputModifiers.LeftMouseButton);
                        window.MouseUp(to, MouseButton.Left, RawInputModifiers.None);
                    }
                    Assert.Equal(new[] { null, "Jump", "Fire" }, root.EventGraph.Connections.Select(edge => edge.SourceAlias));
                    Assert.Equal(3, root.EventGraph.Connections.Select(edge => edge.Handler).Distinct().Count());
                    var roundTrip = System.Text.Json.JsonSerializer.Deserialize<EventGraph>(
                        System.Text.Json.JsonSerializer.Serialize(new EventGraph(root.EventGraph)));
                    Assert.Equal(new[] { null, "Jump", "Fire" }, roundTrip.Connections.Select(edge => edge.SourceAlias));
                    var jump = panel.GetVisualDescendants().OfType<TextBlock>()
                        .Single(port => Equals(port.Tag, "Pulse:Jump"));
                    jump.ContextMenu.Items.OfType<MenuItem>().Single(item => Equals(item.Header, "Remove alias event"))
                        .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
                    Assert.Equal(new[] { null, "Fire" }, root.EventGraph.Connections.Select(edge => edge.SourceAlias));
                    Assert.True(history.Undo());
                    Assert.Equal(new[] { null, "Jump", "Fire" }, root.EventGraph.Connections.Select(edge => edge.SourceAlias));
                    var connect = typeof(GraphPanel).GetMethod("Connect", BindingFlags.Instance | BindingFlags.NonPublic);
                    foreach (var alias in new[] { "Jump", "Fire", "Jump" })
                        connect.Invoke(panel, new object[] { "service", key + "\u001f" + alias, "child", "Receive" });
                    Assert.Equal(new[] { "Jump", "Fire" }, root.EventGraph.Connections
                        .Where(edge => edge.Input == "Receive").Select(edge => edge.SourceAlias));
                    aliasGame.Children.Clear();
                    hooks.Shoot(new PropertyChangedHook { Component = root.Children.Single(item => item.ID == "service") });
                    Assert.False(AliasSelector("Pulse").IsEnabled);
                    root.ReadOnly = true;
                    hooks.Shoot(new PropertyChangedHook { Component = root.Children.Single(item => item.ID == "service") });
                    Assert.False(AliasSelector("Pulse").IsEnabled);
                    return;
                }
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
                if (groupsOnly)
                {
                    void Drag(Point from, Point to)
                    {
                        window.MouseMove(from, RawInputModifiers.None);
                        window.MouseDown(from, MouseButton.Left, RawInputModifiers.None);
                        window.MouseMove(to, RawInputModifiers.LeftMouseButton);
                        window.MouseUp(to, MouseButton.Left, RawInputModifiers.None);
                        window.UpdateLayout();
                    }
                    var groupTestOutput = WindowPoint(new Point(270, 108));
                    var groupTestInput = WindowPoint(new Point(400, 80));
                    Drag(groupTestOutput, groupTestInput);
                    Assert.Single(root.EventGraph.Connections);
                    var add = graphToolbar.Children.OfType<Button>().Single(button => button.Name == "AddGroupButton");
                    Assert.True(add.IsEnabled);
                    var addPoint = add.TranslatePoint(new Point(add.Bounds.Width / 2, add.Bounds.Height / 2), window).Value;
                    window.MouseDown(addPoint, MouseButton.Left, RawInputModifiers.None);
                    window.MouseUp(addPoint, MouseButton.Left, RawInputModifiers.None);
                    var created = Assert.Single(root.EventGraph.Groups);
                    var groupId = created.Id;
                    Assert.True(history.Undo());
                    Assert.Empty(root.EventGraph.Groups);
                    Assert.True(history.Redo());
                    Border GroupBox() => canvas.Children.OfType<Border>()
                        .Single(border => border.Tag is EventGraphGroup group && group.Id == groupId);
                    EventGraphGroup Group() => root.EventGraph.Groups.Single(group => group.Id == groupId);
                    Button Settings() => GroupBox().GetVisualDescendants().OfType<Button>()
                        .Single(button => Equals(button.Tag, "Group settings"));
                    window.UpdateLayout();
                    if (groupResizeOnly)
                    {
                        add.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                        var innerId = root.EventGraph.Groups.Single(item => item.Id != groupId).Id;
                        EventGraphGroup Inner() => root.EventGraph.Groups.Single(item => item.Id == innerId);
                        Border InnerBox() => canvas.Children.OfType<Border>()
                            .Single(border => border.Tag is EventGraphGroup item && item.Id == innerId);
                        void ResizeInner(Vector delta)
                        {
                            window.UpdateLayout();
                            var grip = InnerBox().GetVisualDescendants().OfType<Border>()
                                .Single(border => Equals(border.Tag, "Resize group"));
                            var point = grip.TranslatePoint(new Point(8, 8), window).Value;
                            Drag(point, point + delta * canvas.RenderTransform.Value.M11);
                        }
                        Group().X = 300;
                        Group().Y = 200;
                        Group().Width = 500;
                        Group().Height = 450;
                        Inner().X = 330;
                        Inner().Y = 250;
                        Inner().Width = 300;
                        Inner().Height = 200;
                        Inner().ParentGroupId = groupId;
                        hooks.Shoot(new PropertyChangedHook { Component = root, Property = new Property { Name = "Name" } });
                        window.UpdateLayout();
                        if (navigateCamera)
                        {
                            var anchor = viewport.TranslatePoint(new Point(400, 200), window).Value;
                            window.MouseWheel(anchor, new Vector(0, -2), RawInputModifiers.None);
                            window.UpdateLayout();
                        }
                        ResizeInner(new Vector(250, 250));
                        Assert.Equal(470, Inner().Width, 6);
                        Assert.Equal(400, Inner().Height, 6);
                        Assert.True(history.Undo());
                        Assert.Equal(300, Inner().Width, 6);
                        Assert.Equal(200, Inner().Height, 6);
                        Assert.True(history.Redo());
                        Assert.Equal(470, Inner().Width, 6);
                        Assert.Equal(400, Inner().Height, 6);

                        Inner().Width = 500;
                        Inner().Height = 420;
                        hooks.Shoot(new PropertyChangedHook { Component = root, Property = new Property { Name = "Name" } });
                        window.UpdateLayout();
                        ResizeInner(new Vector(40, 40));
                        Assert.Equal(500, Inner().Width, 6);
                        Assert.Equal(420, Inner().Height, 6);
                        ResizeInner(new Vector(-80, -70));
                        Assert.Equal(420, Inner().Width, 6);
                        Assert.Equal(350, Inner().Height, 6);
                        ResizeInner(new Vector(100, 100));
                        Assert.Equal(470, Inner().Width, 6);
                        Assert.Equal(400, Inner().Height, 6);
                        return;
                    }
                    if (nestedResizeOnly)
                    {
                        add.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                        var innerId = root.EventGraph.Groups.Single(item => item.Id != groupId).Id;
                        var inner = root.EventGraph.Groups.Single(item => item.Id == innerId);
                        Group().X = 280;
                        Group().Y = 180;
                        Group().Width = 400;
                        Group().Height = 340;
                        inner.X = 300;
                        inner.Y = 220;
                        inner.Width = 430;
                        inner.Height = 380;
                        inner.ParentGroupId = groupId;
                        inner.Nodes.Add("child");
                        root.EventGraph.GetNode("child").X = 320;
                        root.EventGraph.GetNode("child").Y = 260;
                        hooks.Shoot(new PropertyChangedHook { Component = root, Property = new Property { Name = "Name" } });
                        window.UpdateLayout();
                        var initialSize = new Size(Box("child").Width, Box("child").Height);
                        Resize("child", new Vector(300, 200));
                        Assert.Equal(360, Box("child").Width, 6);
                        Assert.Equal(260, Box("child").Height, 6);
                        Assert.True(history.Undo());
                        Assert.Equal(initialSize, new Size(Box("child").Width, Box("child").Height));
                        Assert.True(history.Redo());
                        Assert.Equal(360, Box("child").Width, 6);
                        Assert.Equal(260, Box("child").Height, 6);

                        root.EventGraph.GetNode("child").Width = 390;
                        root.EventGraph.GetNode("child").Height = 290;
                        hooks.Shoot(new PropertyChangedHook { Component = root, Property = new Property { Name = "Name" } });
                        window.UpdateLayout();
                        Resize("child", new Vector(40, 40));
                        Assert.Equal(390, Box("child").Width, 6);
                        Assert.Equal(290, Box("child").Height, 6);
                        Resize("child", new Vector(-50, -40));
                        Assert.Equal(340, Box("child").Width, 6);
                        Assert.Equal(250, Box("child").Height, 6);
                        Resize("child", new Vector(100, 100));
                        Assert.Equal(360, Box("child").Width, 6);
                        Assert.Equal(260, Box("child").Height, 6);
                        return;
                    }
                    if (lockOnly)
                    {
                        add.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                        var nestedId = root.EventGraph.Groups.Single(group => group.Id != groupId).Id;
                        EventGraphGroup Nested() => root.EventGraph.Groups.Single(group => group.Id == nestedId);
                        Border NestedBox() => canvas.Children.OfType<Border>()
                            .Single(border => border.Tag is EventGraphGroup group && group.Id == nestedId);
                        Button Lock() => GroupBox().GetVisualDescendants().OfType<Button>()
                            .Single(button => Equals(button.Tag, "Toggle group content lock"));
                        Group().X = 300;
                        Group().Y = 200;
                        Group().Width = 500;
                        Group().Height = 450;
                        Nested().X = 330;
                        Nested().Y = 250;
                        Nested().Width = 350;
                        Nested().Height = 350;
                        Nested().ParentGroupId = groupId;
                        Nested().Nodes.Add("child");
                        Group().Nodes.Add("");
                        root.EventGraph.GetNode("child").X = 350;
                        root.EventGraph.GetNode("child").Y = 300;
                        hooks.Shoot(new PropertyChangedHook { Component = root, Property = new Property { Name = "Name" } });
                        window.UpdateLayout();

                        Assert.Equal("Lock group contents", ToolTip.GetTip(Lock()));
                        Lock().RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                        Assert.True(Group().ContentLocked);
                        Assert.Equal("Unlock group contents", ToolTip.GetTip(Lock()));
                        Assert.True(history.Undo());
                        Assert.False(Group().ContentLocked);
                        Assert.True(history.Redo());
                        Assert.True(Group().ContentLocked);
                        window.UpdateLayout();

                        var directNodePosition = new Point(Canvas.GetLeft(Box("")), Canvas.GetTop(Box("")));
                        Drag(WindowPoint(directNodePosition + new Vector(20, 15)),
                            WindowPoint(directNodePosition + new Vector(40, 25)));
                        Assert.Equal(directNodePosition, new Point(Canvas.GetLeft(Box("")), Canvas.GetTop(Box(""))));
                        Assert.False(Box("").GetVisualDescendants().OfType<Border>()
                            .Single(border => Equals(border.Tag, "Resize node")).IsEnabled);
                        var childPositionBeforeMove = new Point(Canvas.GetLeft(Box("child")), Canvas.GetTop(Box("child")));
                        Drag(WindowPoint(childPositionBeforeMove + new Vector(20, 15)),
                            WindowPoint(childPositionBeforeMove + new Vector(40, 25)));
                        var lockedNodePosition = new Point(Canvas.GetLeft(Box("child")), Canvas.GetTop(Box("child")));
                        Assert.Equal(childPositionBeforeMove + new Vector(20, 10), lockedNodePosition);
                        Assert.Contains("child", Nested().Nodes);
                        Assert.True(Box("child").GetVisualDescendants().OfType<Border>()
                            .Single(border => Equals(border.Tag, "Resize node")).IsEnabled);
                        var sizeBeforeChildResize = new Size(Box("child").Width, Box("child").Height);
                        Resize("child", new Vector(10, 10));
                        Assert.Equal(sizeBeforeChildResize.Width + 10, Box("child").Width, 6);
                        Assert.Equal(sizeBeforeChildResize.Height + 10, Box("child").Height, 6);
                        var nestedTitle = NestedBox().GetVisualDescendants().OfType<Border>()
                            .Single(border => Equals(border.Tag, "Move group"));
                        var nestedTitlePoint = nestedTitle.TranslatePoint(new Point(10, 10), window).Value;
                        var nestedPosition = new Point(Nested().X, Nested().Y);
                        Drag(nestedTitlePoint, nestedTitlePoint + new Vector(40, 20));
                        Assert.Equal(nestedPosition, new Point(Nested().X, Nested().Y));
                        Assert.False(NestedBox().GetVisualDescendants().OfType<Border>()
                            .Single(border => Equals(border.Tag, "Resize group")).IsEnabled);
                        Assert.True(GroupBox().GetVisualDescendants().OfType<Border>()
                            .Single(border => Equals(border.Tag, "Resize group")).IsEnabled);

                        var outputPort = Box("child").GetVisualDescendants().OfType<TextBlock>()
                            .Single(item => Equals(item.Tag, "Pulse"));
                        var inputPort = Box("").GetVisualDescendants().OfType<TextBlock>()
                            .Single(item => item.Text == "> New Handle");
                        Drag(outputPort.TranslatePoint(new Point(outputPort.Bounds.Width - 6, 14), window).Value,
                            inputPort.TranslatePoint(new Point(12, 14), window).Value);
                        Assert.Equal(2, root.EventGraph.Connections.Count);

                        var parentTitle = GroupBox().GetVisualDescendants().OfType<Border>()
                            .Single(border => Equals(border.Tag, "Move group"));
                        var parentTitlePoint = parentTitle.TranslatePoint(new Point(10, 10), window).Value;
                        Drag(parentTitlePoint, parentTitlePoint + new Vector(50, 30));
                        Assert.Equal(nestedPosition + new Vector(50, 30), new Point(Nested().X, Nested().Y));
                        Assert.Equal(lockedNodePosition + new Vector(50, 30),
                            new Point(Canvas.GetLeft(Box("child")), Canvas.GetTop(Box("child"))));
                        Assert.True(Group().ContentLocked);

                        Lock().RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                        Assert.False(Group().ContentLocked);
                        window.UpdateLayout();
                        Assert.True(Box("child").GetVisualDescendants().OfType<Border>()
                            .Single(border => Equals(border.Tag, "Resize node")).IsEnabled);
                        Assert.True(NestedBox().GetVisualDescendants().OfType<Border>()
                            .Single(border => Equals(border.Tag, "Resize group")).IsEnabled);
                        var movedNode = new Point(Canvas.GetLeft(Box("child")), Canvas.GetTop(Box("child")));
                        Drag(WindowPoint(movedNode + new Vector(20, 15)), WindowPoint(movedNode + new Vector(40, 25)));
                        Assert.Equal(movedNode + new Vector(20, 10),
                            new Point(Canvas.GetLeft(Box("child")), Canvas.GetTop(Box("child"))));
                        Assert.Contains("child", Nested().Nodes);
                        var nestedLock = NestedBox().GetVisualDescendants().OfType<Button>()
                            .Single(button => Equals(button.Tag, "Toggle group content lock"));
                        nestedLock.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                        Assert.True(Nested().ContentLocked);
                        Lock().RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                        Lock().RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                        Assert.False(Group().ContentLocked);
                        Assert.True(Nested().ContentLocked);
                        Assert.False(Box("child").GetVisualDescendants().OfType<Border>()
                            .Single(border => Equals(border.Tag, "Resize node")).IsEnabled);
                        Assert.True(NestedBox().GetVisualDescendants().OfType<Border>()
                            .Single(border => Equals(border.Tag, "Resize group")).IsEnabled);
                        return;
                    }
                    if (nestedGroupsOnly)
                    {
                        add.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                        window.UpdateLayout();
                        var nestedId = root.EventGraph.Groups.Single(group => group.Id != groupId).Id;
                        EventGraphGroup Nested() => root.EventGraph.Groups.Single(group => group.Id == nestedId);
                        Border NestedGroupBox() => canvas.Children.OfType<Border>()
                            .Single(border => border.Tag is EventGraphGroup group && group.Id == nestedId);
                        var nestedGroupZoom = canvas.RenderTransform.Value.M11;
                        var nestedResizeGrip = NestedGroupBox().GetVisualDescendants().OfType<Border>()
                            .Single(border => Equals(border.Tag, "Resize group"));
                        var nestedResizePoint = nestedResizeGrip.TranslatePoint(new Point(8, 8), window).Value;
                        Drag(nestedResizePoint, nestedResizePoint + new Vector(-300 * nestedGroupZoom, -250 * nestedGroupZoom));
                        Assert.Equal(160, Nested().Width);
                        Assert.Equal(90, Nested().Height);
                        Nested().X = Group().X + 100;
                        Nested().Y = Group().Y + 40;
                        hooks.Shoot(new PropertyChangedHook { Component = root, Property = new Property { Name = "Name" } });
                        window.UpdateLayout();
                        var nestedTitle = NestedGroupBox().GetVisualDescendants().OfType<Border>()
                            .Single(border => Equals(border.Tag, "Move group"));
                        var nestedTitlePoint = nestedTitle.TranslatePoint(new Point(10, 10), window).Value;
                        var initialNestedPosition = new Point(Nested().X, Nested().Y);
                        Drag(nestedTitlePoint, nestedTitlePoint + new Vector(20 * nestedGroupZoom, 40 * nestedGroupZoom));
                        Assert.Equal(initialNestedPosition.X + 20, Nested().X, 6);
                        Assert.Equal(initialNestedPosition.Y + 40, Nested().Y, 6);
                        Assert.Equal(groupId, Nested().ParentGroupId);
                        var nestedPosition = new Point(Nested().X, Nested().Y);

                        var parentTitle = GroupBox().GetVisualDescendants().OfType<Border>()
                            .Single(border => Equals(border.Tag, "Move group"));
                        var parentTitlePoint = parentTitle.TranslatePoint(new Point(parentTitle.Bounds.Width - 40, 10), window).Value;
                        var parentPosition = new Point(Group().X, Group().Y);
                        Drag(parentTitlePoint, parentTitlePoint + new Vector(50 * nestedGroupZoom, 30 * nestedGroupZoom));
                        Assert.Equal(parentPosition.X + 50, Group().X, 6);
                        Assert.Equal(parentPosition.Y + 30, Group().Y, 6);
                        Assert.Equal(nestedPosition.X + 50, Nested().X, 6);
                        Assert.Equal(nestedPosition.Y + 30, Nested().Y, 6);
                        Assert.True(history.Undo());
                        Assert.Equal(nestedPosition, new Point(Nested().X, Nested().Y));
                        Assert.True(history.Redo());
                        Assert.Equal(nestedPosition.X + 50, Nested().X, 6);
                        Assert.Equal(nestedPosition.Y + 30, Nested().Y, 6);

                        var toggle = GroupBox().GetVisualDescendants().OfType<Button>()
                            .Single(button => Equals(button.Tag, "Toggle group"));
                        toggle.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                        window.UpdateLayout();
                        Assert.False(NestedGroupBox().IsVisible);
                        toggle = GroupBox().GetVisualDescendants().OfType<Button>()
                            .Single(button => Equals(button.Tag, "Toggle group"));
                        toggle.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                        window.UpdateLayout();
                        Assert.True(NestedGroupBox().IsVisible);
                        return;
                    }
                    if (navigateCamera)
                    {
                        var anchor = viewport.TranslatePoint(new Point(400, 200), window).Value;
                        window.MouseWheel(anchor, new Vector(0, -2), RawInputModifiers.None);
                        window.UpdateLayout();
                    }
                    var groupZoom = canvas.RenderTransform.Value.M11;
                    var emptyGrip = GroupBox().GetVisualDescendants().OfType<Border>().Single(border => Equals(border.Tag, "Resize group"));
                    var emptyGripPoint = emptyGrip.TranslatePoint(new Point(8, 8), window).Value;
                    Drag(emptyGripPoint, emptyGripPoint + new Vector(-400 * groupZoom, -300 * groupZoom));
                    Assert.Equal(160, Group().Width);
                    Assert.Equal(90, Group().Height);
                    Assert.True(history.Undo());
                    window.UpdateLayout();
                    var settings = Settings();
                    var settingsPoint = settings.TranslatePoint(new Point(settings.Bounds.Width / 2, settings.Bounds.Height / 2), window).Value;
                    window.MouseDown(settingsPoint, MouseButton.Left, RawInputModifiers.None);
                    window.MouseUp(settingsPoint, MouseButton.Left, RawInputModifiers.None);
                    window.UpdateLayout();
                    Assert.True(settings.Flyout.IsOpen);
                    var editor = Assert.IsType<StackPanel>(((Flyout)settings.Flyout).Content);
                    editor.Children.OfType<TextBox>().Single().Text = "Gameplay";
                    editor.Children.OfType<ColorPicker>().Single().Color = Avalonia.Media.Color.Parse("#80445566");
                    editor.Children.OfType<Button>().Single(button => Equals(button.Content, "Save"))
                        .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                    Assert.Equal("Gameplay", Group().Name);
                    Assert.Equal("#80445566", Group().Color, ignoreCase: true);
                    Assert.True(history.Undo());
                    Assert.Equal("Group", Group().Name);
                    Assert.True(history.Redo());
                    Assert.Equal("Gameplay", Group().Name);
                    window.UpdateLayout();
                    var group = Group();
                    var childStart = new Point(Canvas.GetLeft(Box("child")), Canvas.GetTop(Box("child")));
                    var childEnd = new Point(group.X + 25, group.Y + 45);
                    Drag(WindowPoint(childStart + new Vector(20, 15)), WindowPoint(childEnd + new Vector(20, 15)));
                    Assert.Contains("child", Group().Nodes);
                    var childPosition = new Point(Canvas.GetLeft(Box("child")), Canvas.GetTop(Box("child")));
                    if (collapseOnly)
                    {
                        void Wire(string source, string signal, string target)
                        {
                            window.UpdateLayout();
                            var port = Box(source).GetVisualDescendants().OfType<TextBlock>()
                                .Single(item => Equals(item.Tag, signal));
                            var handle = Box(target).GetVisualDescendants().OfType<TextBlock>()
                                .Single(item => item.Text == "> New Handle");
                            Drag(port.TranslatePoint(new Point(port.Bounds.Width - 6, 14), window).Value,
                                handle.TranslatePoint(new Point(12, 14), window).Value);
                        }
                        void ToggleGroup()
                        {
                            window.UpdateLayout();
                            void AssertHeadingPlacement()
                            {
                                var box = GroupBox();
                                var title = box.GetVisualDescendants().OfType<Border>()
                                    .Single(item => Equals(item.Tag, "Move group"));
                                var toggle = box.GetVisualDescendants().OfType<Button>()
                                    .Single(item => Equals(item.Tag, "Toggle group"));
                                var lockButton = box.GetVisualDescendants().OfType<Button>()
                                    .Single(item => Equals(item.Tag, "Toggle group content lock"));
                                var titleX = title.TranslatePoint(new Point(), box).Value.X;
                                var toggleX = toggle.TranslatePoint(new Point(), box).Value.X;
                                var lockX = lockButton.TranslatePoint(new Point(), box).Value.X;
                                var settingsX = Settings().TranslatePoint(new Point(), box).Value.X;
                                Assert.True(title.Bounds.Width > 0);
                                Assert.Equal(titleX + title.Bounds.Width, toggleX, 4);
                                Assert.Equal(toggleX + toggle.Bounds.Width, lockX, 4);
                                Assert.Equal(lockX + lockButton.Bounds.Width, settingsX, 4);
                            }
                            AssertHeadingPlacement();
                            var button = GroupBox().GetVisualDescendants().OfType<Button>()
                                .Single(item => Equals(item.Tag, "Toggle group"));
                            var point = button.TranslatePoint(new Point(button.Bounds.Width / 2, button.Bounds.Height / 2), window).Value;
                            window.MouseDown(point, MouseButton.Left, RawInputModifiers.None);
                            window.MouseUp(point, MouseButton.Left, RawInputModifiers.None);
                            window.UpdateLayout();
                            AssertHeadingPlacement();
                        }
                        Wire("child", "Pulse", "");
                        Wire("child", "Pulse", "child");
                        Wire("", "Pulse", "child");
                        Assert.Equal(4, root.EventGraph.Connections.Count);
                        Assert.Equal(4, canvas.Children.OfType<Avalonia.Controls.Shapes.Path>().Count());
                        var expandedHeight = Group().Height;
                        var originalGroupPosition = new Point(Group().X, Group().Y);
                        ToggleGroup();
                        Assert.True(Group().Collapsed);
                        Assert.False(Box("child").IsVisible);
                        Assert.Equal(34, GroupBox().Height);
                        Assert.Equal(expandedHeight, Group().Height);
                        Assert.False(GroupBox().GetVisualDescendants().OfType<Border>()
                            .Single(item => Equals(item.Tag, "Resize group")).IsVisible);
                        var lines = canvas.Children.OfType<Avalonia.Controls.Shapes.Path>().ToList();
                        Assert.Equal(3, lines.Count);
                        var pen = new Avalonia.Media.Pen(Avalonia.Media.Brushes.LightSkyBlue, 4);
                        for (var index = 1; index <= 2; index++)
                            Assert.Contains(lines, line => line.Data.StrokeContains(pen,
                                new Point(Group().X - 0.5, Group().Y + GroupBox().Height * index / 3)));
                        Assert.Contains(lines, line => line.Data.StrokeContains(pen,
                            new Point(Group().X + GroupBox().Width + 0.5, Group().Y + GroupBox().Height / 2)));
                        Assert.True(history.Undo());
                        Assert.True(Box("child").IsVisible);
                        Assert.Equal(4, canvas.Children.OfType<Avalonia.Controls.Shapes.Path>().Count());
                        Assert.True(history.Redo());
                        Assert.False(Box("child").IsVisible);
                        window.UpdateLayout();
                        var collapsedTitle = GroupBox().GetVisualDescendants().OfType<Border>()
                            .Single(item => Equals(item.Tag, "Move group"));
                        var collapsedTitlePoint = collapsedTitle.TranslatePoint(new Point(10, 10), window).Value;
                        Drag(collapsedTitlePoint, collapsedTitlePoint + new Vector(50 * groupZoom, 40 * groupZoom));
                        Assert.Equal(originalGroupPosition.X + 50, Group().X, 6);
                        Assert.Equal(originalGroupPosition.Y + 40, Group().Y, 6);
                        Assert.Equal(childPosition.X + 50, root.EventGraph.GetNode("child").X.Value, 6);
                        Assert.Equal(childPosition.Y + 40, root.EventGraph.GetNode("child").Y.Value, 6);
                        Assert.False(Box("child").IsVisible);
                        var sourcePort = Box("").GetVisualDescendants().OfType<TextBlock>().Single(item => Equals(item.Tag, "Pulse"));
                        var sourcePoint = sourcePort.TranslatePoint(new Point(sourcePort.Bounds.Width - 6, 14), window).Value;
                        var hiddenHandle = new Point(Canvas.GetLeft(Box("child")) + 12, Canvas.GetTop(Box("child")) + 50);
                        Drag(sourcePoint, WindowPoint(hiddenHandle));
                        Assert.Equal(4, root.EventGraph.Connections.Count);
                        ToggleGroup();
                        Assert.False(Group().Collapsed);
                        Assert.True(Box("child").IsVisible);
                        Assert.Equal(expandedHeight, GroupBox().Height);
                        Assert.Equal(childPosition.X + 50, Canvas.GetLeft(Box("child")), 6);
                        Assert.Equal(childPosition.Y + 40, Canvas.GetTop(Box("child")), 6);
                        Assert.Equal(4, canvas.Children.OfType<Avalonia.Controls.Shapes.Path>().Count());
                        Assert.True(history.Undo());
                        Assert.True(Group().Collapsed);
                        Assert.True(history.Redo());
                        Assert.False(Group().Collapsed);
                        ToggleGroup();
                        add.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                        var secondGroupId = root.EventGraph.Groups.Last().Id;
                        EventGraphGroup SecondGroup() => root.EventGraph.Groups.Single(item => item.Id == secondGroupId);
                        Border SecondGroupBox() => canvas.Children.OfType<Border>()
                            .Single(item => item.Tag is EventGraphGroup itemGroup && itemGroup.Id == secondGroupId);
                        window.UpdateLayout();
                        var secondTitle = SecondGroupBox().GetVisualDescendants().OfType<Border>()
                            .Single(item => Equals(item.Tag, "Move group"));
                        var secondTitlePoint = secondTitle.TranslatePoint(new Point(10, 10), window).Value;
                        Drag(secondTitlePoint, secondTitlePoint + new Vector(0, -100 * groupZoom));
                        var secondRootStart = new Point(Canvas.GetLeft(Box("")), Canvas.GetTop(Box("")));
                        var secondRootEnd = new Point(SecondGroup().X + 25, SecondGroup().Y + 45);
                        Drag(WindowPoint(secondRootStart + new Vector(20, 15)), WindowPoint(secondRootEnd + new Vector(20, 15)));
                        Assert.Contains("", SecondGroup().Nodes);
                        var secondToggle = SecondGroupBox().GetVisualDescendants().OfType<Button>()
                            .Single(item => Equals(item.Tag, "Toggle group"));
                        var secondTogglePoint = secondToggle.TranslatePoint(
                            new Point(secondToggle.Bounds.Width / 2, secondToggle.Bounds.Height / 2), window).Value;
                        window.MouseDown(secondTogglePoint, MouseButton.Left, RawInputModifiers.None);
                        window.MouseUp(secondTogglePoint, MouseButton.Left, RawInputModifiers.None);
                        window.UpdateLayout();
                        Assert.True(SecondGroup().Collapsed);
                        Assert.False(Box("").IsVisible);
                        Assert.False(Box("child").IsVisible);
                        Assert.Equal(3, canvas.Children.OfType<Avalonia.Controls.Shapes.Path>().Count());
                        ToggleGroup();
                        Assert.True(Box("child").IsVisible);
                        Assert.False(Box("").IsVisible);
                        Assert.Equal(4, canvas.Children.OfType<Avalonia.Controls.Shapes.Path>().Count());
                        return;
                    }
                    var nodeSizeBeforeGroupResize = new Size(Box("child").Width, Box("child").Height);
                    Resize("child", new Vector(300 * groupZoom, 300 * groupZoom));
                    Assert.Equal(Group().X + Group().Width - Canvas.GetLeft(Box("child")), Box("child").Width, 6);
                    Assert.Equal(Group().Y + Group().Height - Canvas.GetTop(Box("child")), Box("child").Height, 6);
                    Assert.Equal(Box("child").Width, root.EventGraph.GetNode("child").Width);
                    Assert.Equal(Box("child").Height, root.EventGraph.GetNode("child").Height);
                    Assert.True(history.Undo());
                    Assert.Equal(nodeSizeBeforeGroupResize, new Size(Box("child").Width, Box("child").Height));
                    Assert.True(history.Redo());
                    Assert.Equal(Group().X + Group().Width - Canvas.GetLeft(Box("child")), Box("child").Width, 6);
                    Assert.True(history.Undo());
                    window.UpdateLayout();
                    var initialEdgeBounds = Assert.Single(canvas.Children.OfType<Avalonia.Controls.Shapes.Path>()).Data.Bounds;
                    window.UpdateLayout();
                    var title = GroupBox().GetVisualDescendants().OfType<Border>().Single(border => Equals(border.Tag, "Move group"));
                    var titlePoint = title.TranslatePoint(new Point(10, 10), window).Value;
                    Drag(titlePoint, titlePoint + new Vector(50 * groupZoom, 40 * groupZoom));
                    Assert.Equal(group.X + 50, Group().X, 6);
                    Assert.Equal(group.Y + 40, Group().Y, 6);
                    Assert.Equal(childPosition.X + 50, Canvas.GetLeft(Box("child")), 6);
                    Assert.Equal(childPosition.Y + 40, Canvas.GetTop(Box("child")), 6);
                    Assert.NotEqual(initialEdgeBounds, Assert.Single(canvas.Children.OfType<Avalonia.Controls.Shapes.Path>()).Data.Bounds);
                    Assert.True(history.Undo());
                    Assert.Equal(childPosition, new Point(Canvas.GetLeft(Box("child")), Canvas.GetTop(Box("child"))));
                    Assert.True(history.Redo());
                    window.UpdateLayout();
                    var beforeResize = new Point(Canvas.GetLeft(Box("child")), Canvas.GetTop(Box("child")));
                    var grip = GroupBox().GetVisualDescendants().OfType<Border>().Single(border => Equals(border.Tag, "Resize group"));
                    var gripPoint = grip.TranslatePoint(new Point(8, 8), window).Value;
                    var originalWidth = Group().Width;
                    var originalHeight = Group().Height;
                    var minimumWidth = Math.Max(160, beforeResize.X + Box("child").Width - Group().X);
                    var minimumHeight = Math.Max(90, beforeResize.Y + Box("child").Height - Group().Y);
                    Drag(gripPoint, gripPoint + new Vector(-300 * groupZoom, -250 * groupZoom));
                    Assert.Equal(minimumWidth, Group().Width, 6);
                    Assert.Equal(minimumHeight, Group().Height, 6);
                    Assert.Equal(beforeResize, new Point(Canvas.GetLeft(Box("child")), Canvas.GetTop(Box("child"))));
                    Assert.Contains("child", Group().Nodes);
                    Assert.True(history.Undo());
                    Assert.Equal(originalWidth, Group().Width, 6);
                    Assert.Equal(originalHeight, Group().Height, 6);
                    Assert.True(history.Redo());
                    Assert.Equal(minimumWidth, Group().Width, 6);
                    Assert.Equal(minimumHeight, Group().Height, 6);
                    Assert.True(history.Undo());
                    window.UpdateLayout();
                    grip = GroupBox().GetVisualDescendants().OfType<Border>().Single(border => Equals(border.Tag, "Resize group"));
                    gripPoint = grip.TranslatePoint(new Point(8, 8), window).Value;
                    Drag(gripPoint, gripPoint + new Vector(300 * groupZoom, 0));
                    var rootStart = new Point(Canvas.GetLeft(Box("")), Canvas.GetTop(Box("")));
                    var rootEnd = new Point(Group().X + 410, Group().Y + 45);
                    Drag(WindowPoint(rootStart + new Vector(20, 15)), WindowPoint(rootEnd + new Vector(20, 15)));
                    Assert.Contains("", Group().Nodes);
                    Assert.Contains("child", Group().Nodes);
                    var expectedWidth = Math.Max(Canvas.GetLeft(Box("")) + Box("").Width,
                        Canvas.GetLeft(Box("child")) + Box("child").Width) - Group().X;
                    var expectedHeight = Math.Max(Canvas.GetTop(Box("")) + Box("").Height,
                        Canvas.GetTop(Box("child")) + Box("child").Height) - Group().Y;
                    grip = GroupBox().GetVisualDescendants().OfType<Border>().Single(border => Equals(border.Tag, "Resize group"));
                    gripPoint = grip.TranslatePoint(new Point(8, 8), window).Value;
                    Drag(gripPoint, gripPoint + new Vector(-500 * groupZoom, -250 * groupZoom));
                    Assert.Equal(expectedWidth, Group().Width, 6);
                    Assert.Equal(expectedHeight, Group().Height, 6);
                    Assert.True(history.Undo());
                    window.UpdateLayout();
                    var partial = new Point(Group().X - Box("child").Width / 4, Group().Y + 45);
                    var originalNodePosition = new Point(Canvas.GetLeft(Box("child")), Canvas.GetTop(Box("child")));
                    Drag(WindowPoint(originalNodePosition + new Vector(20, 15)), WindowPoint(partial + new Vector(20, 15)));
                    Assert.DoesNotContain("child", Group().Nodes);
                    Assert.True(history.Undo());
                    Assert.Contains("child", Group().Nodes);
                    window.UpdateLayout();
                    var outside = new Point(Group().X + Group().Width + 30, Group().Y + 45);
                    var nodePosition = new Point(Canvas.GetLeft(Box("child")), Canvas.GetTop(Box("child")));
                    Drag(WindowPoint(nodePosition + new Vector(20, 15)), WindowPoint(outside + new Vector(20, 15)));
                    Assert.DoesNotContain("child", Group().Nodes);
                    Assert.True(history.Undo());
                    Assert.Contains("child", Group().Nodes);
                    settings = Settings();
                    editor = Assert.IsType<StackPanel>(((Flyout)settings.Flyout).Content);
                    editor.Children.OfType<Button>().Single(button => Equals(button.Content, "Delete group"))
                        .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                    Assert.Empty(root.EventGraph.Groups);
                    Assert.NotNull(Box("child"));
                    Assert.Single(root.EventGraph.Connections);
                    Assert.True(history.Undo());
                    Assert.Contains("child", Group().Nodes);
                    add.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                    var secondGroup = root.EventGraph.Groups.Last();
                    window.UpdateLayout();
                    nodePosition = new Point(Canvas.GetLeft(Box("child")), Canvas.GetTop(Box("child")));
                    var overlapping = new Point(secondGroup.X + 80, secondGroup.Y + 45);
                    Drag(WindowPoint(nodePosition + new Vector(20, 15)), WindowPoint(overlapping + new Vector(20, 15)));
                    Assert.DoesNotContain("child", Group().Nodes);
                    Assert.Contains("child", root.EventGraph.Groups.Single(item => item.Id == secondGroup.Id).Nodes);
                    Assert.True(history.Undo());
                    Assert.Contains("child", Group().Nodes);
                    Assert.DoesNotContain("child", root.EventGraph.Groups.Single(item => item.Id == secondGroup.Id).Nodes);
                    Assert.True(history.Undo());
                    var legacyGroup = Group();
                    var legacyNode = root.EventGraph.GetNode("child");
                    legacyNode.X = legacyGroup.X - 20;
                    legacyNode.Y = legacyGroup.Y - 20;
                    hooks.Shoot(new PropertyChangedHook { Component = root, Property = new Property { Name = "Name" } });
                    window.UpdateLayout();
                    var legacySize = new Size(Group().Width, Group().Height);
                    var legacyGrip = GroupBox().GetVisualDescendants().OfType<Border>().Single(border => Equals(border.Tag, "Resize group"));
                    var legacyGripPoint = legacyGrip.TranslatePoint(new Point(8, 8), window).Value;
                    var beforeLegacyResize = saves;
                    Drag(legacyGripPoint, legacyGripPoint + new Vector(-100 * groupZoom, -100 * groupZoom));
                    Assert.Equal(legacySize, new Size(Group().Width, Group().Height));
                    Assert.Equal(beforeLegacyResize, saves);
                    Assert.True(saves > initialSaves);
                    return;
                }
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
                TextBlock NewHandle(string key) => Box(key).GetVisualDescendants().OfType<TextBlock>()
                    .Single(port => port.Text == "> New Handle");
                List<TextBlock> HandlerRows(string key) => Box(key).GetVisualDescendants().OfType<TextBlock>()
                    .Where(port => port.Tag is EventConnection).ToList();
                Assert.Equal("> " + connection.Handler, Assert.Single(HandlerRows("child")).Text);
                Assert.StartsWith("> ", Box("child").GetVisualDescendants().OfType<TextBlock>()
                    .Single(port => port.Tag is EventInputDefinition input && input.Name == "Receive").Text);
                window.UpdateLayout();
                var newHandle = NewHandle("child");
                var secondTarget = newHandle.TranslatePoint(new Point(newHandle.Bounds.Width - 10, 14), window).Value;
                window.MouseDown(output, MouseButton.Left, RawInputModifiers.None);
                window.MouseMove(secondTarget, RawInputModifiers.LeftMouseButton);
                window.MouseUp(secondTarget, MouseButton.Left, RawInputModifiers.None);
                Assert.Equal(2, root.EventGraph.Connections.Count);
                Assert.Equal(2, root.EventGraph.Connections.Select(edge => edge.Handler).Distinct().Count());
                Assert.Equal(2, root.EventGraph.Handlers.Count);
                window.UpdateLayout();
                var handlerRows = HandlerRows("child");
                Assert.Equal(2, handlerRows.Count);
                var curves = canvas.Children.OfType<Avalonia.Controls.Shapes.Path>().ToList();
                Assert.Equal(2, curves.Count);
                foreach (var row in handlerRows)
                {
                    var center = row.TranslatePoint(new Point(0, 14), canvas).Value;
                    var endpoint = new Point(Canvas.GetLeft(Box("child")) - 0.5, center.Y - 1);
                    Assert.True(curves.Count(curve => curve.Data.StrokeContains(
                        new Avalonia.Media.Pen(Avalonia.Media.Brushes.LightSkyBlue, 4), endpoint)) == 1,
                        $"Row endpoint {endpoint}; curves: {string.Join(", ", curves.Select(curve => curve.Data.Bounds))}");
                }
                handlerRows[1].ContextMenu.Items.OfType<MenuItem>().Single()
                    .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
                Assert.Single(root.EventGraph.Connections);
                Assert.Single(HandlerRows("child"));
                Assert.Equal(2, root.EventGraph.Handlers.Count);
                Assert.True(history.Undo());
                Assert.Equal(2, HandlerRows("child").Count);
                Assert.True(history.Undo());
                Assert.Single(HandlerRows("child"));
                if (handlerRowsOnly) return;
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
                            var item = component == null
                                ? Assert.IsType<MenuItem>(Assert.Single(menu.Items))
                                : menu.Items.OfType<MenuItem>().Single(item => Equals(item.Header, "Explorer action"));
                            Assert.True(item.Bounds.Width > 0 && item.Bounds.Height > 0);
                            var position = item.TranslatePoint(new Point(0, 0), menu).Value;
                            Assert.True(position.X >= 0 && position.Y >= 0);
                            Assert.True(position.X + item.Bounds.Width <= menu.Bounds.Width);
                            Assert.True(position.Y + item.Bounds.Height <= menu.Bounds.Height);
                            Assert.InRange(menu.Bounds.Height - menu.Items.OfType<Control>().Sum(control => control.Bounds.Height), 0, 30);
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
                Assert.StartsWith("> ", Input("child", "Pause").Text);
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
                ConnectInput("child", "Pause", "", "Pulse");
                ConnectInput("child", "Unpause", "", "Pulse");
                Assert.Equal(new[] { "Pause", "Unpause" }, root.EventGraph.Connections.Where(edge => edge.Input != null).Select(edge => edge.Input));
                Assert.Equal(retainedHandlers, root.EventGraph.Handlers.Count);
                Assert.True(history.Undo());
                Assert.True(history.Undo());
                Assert.Equal(beforeInputs, root.EventGraph.Connections.Count);
                Assert.True(history.Redo());
                Assert.Equal("Pause", Assert.Single(root.EventGraph.Connections, edge => edge.Input != null).Input);
                Toggle("child");
                Assert.Equal("Pause", Assert.Single(Box("child").GetVisualDescendants().OfType<TextBlock>()
                    .Select(port => port.Tag).OfType<EventInputDefinition>()).Name);
                Toggle("child");
                Assert.True(history.Undo());
                Assert.True(history.Undo());
                CheckMenu(Input("child", "Pause"));
                Input("child", "Pause").ContextMenu.Items.OfType<MenuItem>().Single()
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
    public async Task GraphShowsOnlyAccessibleChildrenAndRefreshesWhenAccessChanges()
    {
        await AvaloniaTestSession.Run(() =>
        {
            var project = ComponentCreationTests.MakeProject();
            var parent = Definition("Parent");
            var root = Definition("Root", runtimeBase: typeof(SignalGraphEntity));
            var child = Definition("Child", runtimeBase: typeof(SignalGraphEntity));
            var privateChild = Definition("Private", runtimeBase: typeof(SignalGraphEntity));
            var publicChild = Definition("Public", runtimeBase: typeof(SignalGraphEntity));
            var grandchild = Definition("Grandchild", runtimeBase: typeof(SignalGraphEntity));
            var localChild = Definition("Local", runtimeBase: typeof(SignalGraphEntity));
            void Add(Component owner, Component node, string id, bool definitionChild = true)
            {
                WithID(node, id);
                owner.Children.Add(node);
                if (definitionChild) owner.DefinitionChildren.Add(node);
                typeof(Component).GetProperty(nameof(Component.ParentComponent)).SetValue(node, owner);
            }
            Add(parent, root, "root");
            Add(root, child, "child");
            Add(child, privateChild, "private");
            Add(child, publicChild, "public");
            Add(publicChild, grandchild, "grandchild");
            Add(child, localChild, "local", definitionChild: false);
            publicChild.Public = true;
            grandchild.Public = true;
            var connection = new EventConnection
            {
                Source = "child/private", Signal = "Pulse", EventType = typeof(EventSystemTests.Ping).FullName,
                Target = "", Input = "Receive"
            };
            root.EventGraph.Connections.Add(connection);
            root.EventGraph.Connections.Add(new EventConnection
            {
                Source = "", Signal = "Pulse", EventType = typeof(EventSystemTests.Ping).FullName,
                Target = "child/private", Input = "Receive"
            });
            root.EventGraph.Connections.Add(new EventConnection
            {
                Source = "child/private", Signal = "Pulse", EventType = typeof(EventSystemTests.Ping).FullName,
                Target = "child/private", Input = "Receive"
            });
            var group = new EventGraphGroup { Name = "Child group", Nodes = new List<string> { "child" } };
            root.EventGraph.Groups.Add(group);
            var hooks = (IHookModel)Activator.CreateInstance(typeof(Component).Assembly.GetType("TypeD.Models.HookModel", true));
            var selection = Proxy<INodeSelectionModel>((method, _) => method.Name switch
            {
                "get_Project" => project, "get_OpenedComponent" => root, _ => null
            });
            var resources = Proxy<IResourceModel>((method, _) =>
            {
                var service = method.GetGenericArguments()[0];
                if (service == typeof(IHookModel)) return hooks;
                if (service == typeof(INodeSelectionModel)) return selection;
                if (service == typeof(IIconModel)) return Proxy<IIconModel>((_, _) => null);
                if (service == typeof(IComponentProvider)) return Proxy<IComponentProvider>((_, _) => null);
                throw new InvalidOperationException(service.Name);
            });
            using var panel = new GraphPanel(project, resources);
            var window = new Window { Width = 1300, Height = 800, Content = panel };
            window.Show();
            window.UpdateLayout();
            try
            {
                var canvas = panel.FindControl<Canvas>("GraphCanvas");
                string[] Keys() => canvas.Children.OfType<Border>().Select(box => box.Tag).OfType<string>().ToArray();
                Border[] Markers() => canvas.Children.OfType<Border>()
                    .Where(box => Equals(box.Tag, "Hidden node marker")).ToArray();
                int Lines() => canvas.Children.OfType<Avalonia.Controls.Shapes.Path>().Count();
                Assert.Contains("child", Keys());
                Assert.Contains("child/public", Keys());
                Assert.Contains("child/public/grandchild", Keys());
                Assert.Contains("child/local", Keys());
                Assert.DoesNotContain("child/private", Keys());
                Assert.Single(Markers());
                Assert.Equal(3, Lines());
                Assert.Same(connection, root.EventGraph.Connections[0]);
                Assert.True(Markers()[0].IsHitTestVisible);
                var marker = Assert.Single(Markers());
                var pen = new Avalonia.Media.Pen(Avalonia.Media.Brushes.White, 4);
                bool LineAt(Point point) => canvas.Children.OfType<Avalonia.Controls.Shapes.Path>()
                    .Any(line => line.Data.StrokeContains(pen, point));
                var markerY = Canvas.GetTop(marker) + marker.Height / 2;
                Assert.True(LineAt(new Point(Canvas.GetLeft(marker) - 1, markerY)));
                Assert.True(LineAt(new Point(Canvas.GetLeft(marker) + marker.Width + 1, markerY)));

                var missing = new EventConnection
                {
                    Source = "child/private", Signal = "Pulse", EventType = typeof(EventSystemTests.Ping).FullName,
                    Target = "missing", Input = "Receive"
                };
                root.EventGraph.Connections.Add(missing);
                hooks.Shoot(new ComponentPublicStateChangedHook { Parent = child, Child = privateChild });
                Assert.Contains("missing", Keys());
                root.EventGraph.Connections.Remove(missing);
                hooks.Shoot(new ComponentPublicStateChangedHook { Parent = child, Child = privateChild });

                marker = Assert.Single(Markers());
                var markerPosition = new Point(Canvas.GetLeft(marker), Canvas.GetTop(marker));
                typeof(GraphPanel).GetMethod("MoveNode", BindingFlags.Instance | BindingFlags.NonPublic)
                    .Invoke(panel, new object[] { "child", new Vector(25, 40) });
                typeof(GraphPanel).GetMethod("DrawEdges", BindingFlags.Instance | BindingFlags.NonPublic)
                    .Invoke(panel, new object[] { null });
                marker = Assert.Single(Markers());
                Assert.Equal(markerPosition + new Vector(25, 40), new Point(Canvas.GetLeft(marker), Canvas.GetTop(marker)));

                group.Collapsed = true;
                hooks.Shoot(new ComponentPublicStateChangedHook { Parent = child, Child = privateChild });
                Assert.Empty(Markers());
                Assert.Equal(2, Lines());
                var groupBox = canvas.Children.OfType<Border>()
                    .Single(box => box.Tag is EventGraphGroup item && item.Id == group.Id);
                var groupY = Canvas.GetTop(groupBox) + groupBox.Height / 2;
                Assert.True(LineAt(new Point(Canvas.GetLeft(groupBox) - 1, groupY)));
                Assert.True(LineAt(new Point(Canvas.GetLeft(groupBox) + groupBox.Width + 1, groupY)));
                group.Collapsed = false;
                hooks.Shoot(new ComponentPublicStateChangedHook { Parent = child, Child = privateChild });
                Assert.Single(Markers());
                Assert.Equal(3, Lines());

                privateChild.Public = true;
                hooks.Shoot(new ComponentPublicStateChangedHook { Parent = child, Child = privateChild });
                Assert.Contains("child/private", Keys());
                Assert.Empty(Markers());
                Assert.Equal(3, Lines());

                publicChild.Public = false;
                hooks.Shoot(new ComponentPublicStateChangedHook { Parent = child, Child = publicChild });
                Assert.DoesNotContain("child/public", Keys());
                Assert.DoesNotContain("child/public/grandchild", Keys());
                Assert.Contains("child/local", Keys());

                privateChild.Public = false;
                hooks.Shoot(new ComponentPublicStateChangedHook { Parent = child, Child = privateChild });
                Assert.DoesNotContain("child/private", Keys());
                Assert.Single(Markers());
                Assert.Same(connection, root.EventGraph.Connections[0]);

                privateChild.Removed = true;
                hooks.Shoot(new ComponentRemovedStateChangedHook { Parent = child, Child = privateChild });
                Assert.DoesNotContain("child/private", Keys());
                privateChild.Removed = false;
                privateChild.Public = true;
                hooks.Shoot(new ComponentRemovedStateChangedHook { Parent = child, Child = privateChild });
                Assert.Contains("child/private", Keys());
                Assert.Same(connection, root.EventGraph.Connections[0]);
            }
            finally { window.Close(); }
        });
    }

    [Fact]
    public async Task HiddenMarkersCanBeDraggedSavedAndUndone()
    {
        await AvaloniaTestSession.Run(() =>
        {
            var project = ComponentCreationTests.MakeProject();
            var root = Definition("Root", runtimeBase: typeof(SignalGraphEntity));
            var child = Definition("Child", runtimeBase: typeof(SignalGraphEntity));
            var hidden = Definition("Private", runtimeBase: typeof(SignalGraphEntity));
            WithID(child, "child");
            WithID(hidden, "private");
            root.Children.Add(child);
            root.DefinitionChildren.Add(child);
            child.Children.Add(hidden);
            child.DefinitionChildren.Add(hidden);
            typeof(Component).GetProperty(nameof(Component.ParentComponent)).SetValue(child, root);
            typeof(Component).GetProperty(nameof(Component.ParentComponent)).SetValue(hidden, child);
            root.EventGraph.Nodes.Add(new EventGraphNode { Key = "child", X = 350, Y = 100 });
            root.EventGraph.Connections.Add(new EventConnection
            {
                Source = "child/private", Signal = "Pulse", EventType = typeof(EventSystemTests.Ping).FullName,
                Target = "", Input = "Receive"
            });
            root.EventGraph.Groups.Add(new EventGraphGroup
            {
                X = 320, Y = 60, Width = 400, Height = 300,
                Nodes = new List<string> { "child" }, ContentLocked = true
            });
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
                if (service == typeof(INodeSelectionModel)) return selection;
                if (service == typeof(ICommandHistoryModel)) return history;
                if (service == typeof(IComponentProvider)) return Proxy<IComponentProvider>((_, _) => null);
                if (service == typeof(IProjectModel)) return Proxy<IProjectModel>((_, _) => null);
                if (service == typeof(ILogModel)) return Proxy<ILogModel>((_, _) => null);
                if (service == typeof(IIconModel)) return Proxy<IIconModel>((_, _) => null);
                throw new InvalidOperationException(service.Name);
            });
            using var panel = new GraphPanel(project, resources);
            var window = new Window { Width = 1300, Height = 800, Content = panel };
            window.Show();
            window.UpdateLayout();
            try
            {
                var canvas = panel.FindControl<Canvas>("GraphCanvas");
                Border Marker() => Assert.Single(canvas.Children.OfType<Border>(),
                    box => Equals(box.Tag, "Hidden node marker"));
                Point Position() => new(Canvas.GetLeft(Marker()), Canvas.GetTop(Marker()));
                void Refresh() => hooks.Shoot(new ComponentPublicStateChangedHook { Parent = child, Child = hidden });
                void Drag(Vector delta)
                {
                    window.UpdateLayout();
                    var marker = Marker();
                    var start = Position();
                    var point = marker.TranslatePoint(new Point(marker.Width / 2, marker.Height / 2), window).Value;
                    window.MouseMove(point, RawInputModifiers.None);
                    window.MouseDown(point, MouseButton.Left, RawInputModifiers.None);
                    window.MouseMove(point + delta, RawInputModifiers.LeftMouseButton);
                    if (marker.IsHitTestVisible)
                    {
                        Assert.Equal(start + delta, Position());
                        var line = Assert.Single(canvas.Children.OfType<Avalonia.Controls.Shapes.Path>());
                        var movedMarker = Marker();
                        var endpoint = new Point(Canvas.GetLeft(movedMarker) + movedMarker.Width + 1,
                            Canvas.GetTop(movedMarker) + movedMarker.Height / 2);
                        Assert.True(line.Data.StrokeContains(new Avalonia.Media.Pen(Avalonia.Media.Brushes.White, 4), endpoint));
                    }
                    window.MouseUp(point + delta, MouseButton.Left, RawInputModifiers.None);
                    window.UpdateLayout();
                }

                var initial = Position();
                Assert.False(Marker().IsHitTestVisible);
                Drag(new Vector(50, 30));
                Assert.Equal(initial, Position());
                Assert.Null(root.EventGraph.GetNode("child/private"));

                root.EventGraph.Groups[0].ContentLocked = false;
                Refresh();
                Assert.True(Marker().IsHitTestVisible);
                var delta = new Vector(50, 30);
                Drag(delta);
                Assert.Equal(initial + delta, Position());
                Assert.Equal(50, root.EventGraph.GetNode("child/private").HiddenMarkerX);
                Assert.Equal(30, root.EventGraph.GetNode("child/private").HiddenMarkerY);
                Refresh();
                Assert.Equal(initial + delta, Position());
                Assert.True(history.Undo());
                Assert.Equal(initial, Position());
                Assert.True(history.Redo());
                Assert.Equal(initial + delta, Position());

                window.UpdateLayout();
                var marker = Marker();
                var point = marker.TranslatePoint(new Point(marker.Width / 2, marker.Height / 2), window).Value;
                IPointer pointer = null;
                EventHandler<PointerPressedEventArgs> pressed = (_, e) => pointer = e.Pointer;
                window.MouseMove(point, RawInputModifiers.None);
                window.AddHandler(InputElement.PointerPressedEvent, pressed, Avalonia.Interactivity.RoutingStrategies.Tunnel, true);
                window.MouseDown(point, MouseButton.Left, RawInputModifiers.None);
                window.RemoveHandler(InputElement.PointerPressedEvent, pressed);
                window.MouseMove(point + new Vector(30, 20), RawInputModifiers.LeftMouseButton);
                Assert.Equal(initial + delta + new Vector(30, 20), Position());
                Assert.NotNull(pointer);
                pointer.Capture(null);
                window.MouseUp(point + new Vector(30, 20), MouseButton.Left, RawInputModifiers.None);
                Assert.Equal(initial + delta, Position());

                typeof(GraphPanel).GetMethod("MoveNode", BindingFlags.Instance | BindingFlags.NonPublic)
                    .Invoke(panel, new object[] { "child", new Vector(20, 15) });
                typeof(GraphPanel).GetMethod("DrawEdges", BindingFlags.Instance | BindingFlags.NonPublic)
                    .Invoke(panel, new object[] { null });
                Assert.Equal(initial + delta + new Vector(20, 15), Position());

                hidden.Public = true;
                Refresh();
                Assert.DoesNotContain(canvas.Children.OfType<Border>(), box => Equals(box.Tag, "Hidden node marker"));
                hidden.Public = false;
                Refresh();
                Assert.Equal(initial + delta, Position());

                root.ReadOnly = true;
                Refresh();
                Assert.False(Marker().IsHitTestVisible);
                Drag(new Vector(50, 30));
                Assert.Equal(initial + delta, Position());
            }
            finally { window.Close(); }
        });
    }

    [Fact]
    public async Task AddedChildImportsLayoutAndShowsInheritedConnectionsReadOnly()
    {
        await AvaloniaTestSession.Run(() =>
        {
            var project = ComponentCreationTests.MakeProject();
            var root = Definition("Root", runtimeBase: typeof(SignalGraphEntity));
            Component Child(string id)
            {
                var child = Definition("Child", runtimeBase: typeof(SignalGraphEntity));
                WithID(child, id);
                var visible = Definition("Visible", runtimeBase: typeof(SignalGraphEntity));
                var hidden = Definition("Hidden", runtimeBase: typeof(SignalGraphEntity));
                WithID(visible, "visible");
                WithID(hidden, "hidden");
                visible.Public = true;
                foreach (var node in new[] { visible, hidden })
                {
                    child.Children.Add(node);
                    child.DefinitionChildren.Add(node);
                    typeof(Component).GetProperty(nameof(Component.ParentComponent)).SetValue(node, child);
                }
                child.EventGraph.Nodes.Add(new EventGraphNode { Key = "", X = 40, Y = 80, Width = 260, ConnectedEventsOnly = true });
                child.EventGraph.Nodes.Add(new EventGraphNode { Key = "visible", X = 400, Y = 300, ConnectedEventsOnly = true });
                child.EventGraph.Groups.Add(new EventGraphGroup
                {
                    Id = "inside", Name = "Inside", X = 380, Y = 250, Width = 350, Height = 400,
                    Nodes = new List<string> { "visible" }
                });
                var ping = typeof(EventSystemTests.Ping).FullName;
                child.EventGraph.Connections.Add(new EventConnection
                {
                    Source = "", Signal = "Pulse", EventType = ping, Target = "visible", Input = "Receive"
                });
                child.EventGraph.Connections.Add(new EventConnection
                {
                    Source = "visible", Signal = "Pulse", EventType = ping, Target = "", Handler = "OnChild"
                });
                child.EventGraph.Connections.Add(new EventConnection
                {
                    Source = "hidden", Signal = "Pulse", EventType = ping, Target = "", Handler = "OnHidden"
                });
                child.EventGraph.Connections.Add(new EventConnection
                {
                    Source = "", Signal = "Pulse", EventType = ping, Target = "hidden", Input = "Receive"
                });
                return child;
            }

            var hooks = (IHookModel)Activator.CreateInstance(typeof(Component).Assembly.GetType("TypeD.Models.HookModel", true));
            var history = (ICommandHistoryModel)Activator.CreateInstance(typeof(Component).Assembly.GetType("TypeD.Models.CommandHistoryModel", true));
            var componentModel = (IComponentModel)Activator.CreateInstance(typeof(Component).Assembly.GetType("TypeD.Models.ComponentModel", true));
            var selection = Proxy<INodeSelectionModel>((method, _) => method.Name switch
            {
                "get_Project" => project, "get_OpenedComponent" => root, _ => null
            });
            var saves = 0;
            var definition = Child("definition");
            var useDefinition = false;
            var resources = Proxy<IResourceModel>((method, _) =>
            {
                var service = method.GetGenericArguments()[0];
                if (service == typeof(IHookModel)) return hooks;
                if (service == typeof(INodeSelectionModel)) return selection;
                if (service == typeof(ICommandHistoryModel)) return history;
                if (service == typeof(IComponentProvider)) return Proxy<IComponentProvider>((call, args) =>
                {
                    if (call.Name == "Save") saves++;
                    if (call.Name == "Load" && useDefinition && Equals(args[1], definition.FullName)) return definition;
                    return null;
                });
                if (service == typeof(IProjectModel)) return Proxy<IProjectModel>((_, _) => null);
                if (service == typeof(IUINotifyModel)) return Proxy<IUINotifyModel>((_, _) => null);
                if (service == typeof(ILogModel)) return Proxy<ILogModel>((_, _) => null);
                if (service == typeof(IIconModel)) return Proxy<IIconModel>((_, _) => null);
                throw new InvalidOperationException(service.Name);
            });
            componentModel.Init(resources);
            using var panel = new GraphPanel(project, resources);
            var window = new Window { Width = 1300, Height = 800, Content = panel };
            window.Show();
            window.UpdateLayout();
            try
            {
                var child = Child("first");
                componentModel.AddExisting(project, root, child);
                var group = Assert.Single(root.EventGraph.Groups, item => item.ImportedComponentKey == "first");
                var nestedGroup = Assert.Single(root.EventGraph.Groups, item => item.Name == "Inside");
                Assert.Equal(child.Name, group.Name);
                Assert.Contains("first", group.Nodes);
                Assert.Equal(group.Id, nestedGroup.ParentGroupId);
                Assert.Equal(new[] { "first/visible" }, nestedGroup.Nodes);
                Assert.DoesNotContain("first/hidden", root.EventGraph.Nodes.Select(node => node.Key));
                var self = root.EventGraph.GetNode("first");
                var visible = root.EventGraph.GetNode("first/visible");
                Assert.Equal(360, visible.X.Value - self.X.Value);
                Assert.Equal(220, visible.Y.Value - self.Y.Value);
                Assert.Equal(260, self.Width);
                Assert.Equal(4, child.EventGraph.Connections.Count);
                Assert.Empty(root.EventGraph.Connections);
                Assert.True(saves >= 2);

                var canvas = panel.FindControl<Canvas>("GraphCanvas");
                Border Box(string key) => canvas.Children.OfType<Border>().Single(box => Equals(box.Tag, key));
                Border GroupBox(string id) => canvas.Children.OfType<Border>()
                    .Single(box => box.Tag is EventGraphGroup item && item.Id == id);
                bool ResizeEnabled(Border box, string tag) => box.GetVisualDescendants().OfType<Border>()
                    .Single(border => Equals(border.Tag, tag)).IsEnabled;
                Assert.True(group.ContentLocked);
                Assert.False(nestedGroup.ContentLocked);
                Assert.False(ResizeEnabled(Box("first"), "Resize node"));
                Assert.False(ResizeEnabled(GroupBox(nestedGroup.Id), "Resize group"));
                Assert.True(ResizeEnabled(Box("first/visible"), "Resize node"));
                GroupBox(group.Id).GetVisualDescendants().OfType<Button>()
                    .Single(button => Equals(button.Tag, "Toggle group content lock"))
                    .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                Assert.False(root.EventGraph.Groups.Single(item => item.Id == group.Id).ContentLocked);
                Assert.True(ResizeEnabled(Box("first"), "Resize node"));
                Assert.True(ResizeEnabled(GroupBox(nestedGroup.Id), "Resize group"));
                Assert.True(history.Undo());
                Assert.True(root.EventGraph.Groups.Single(item => item.Id == group.Id).ContentLocked);
                var inheritedLines = canvas.Children.OfType<Avalonia.Controls.Shapes.Path>()
                    .Count(line => line.StrokeDashArray?.Count > 0);
                Assert.Equal(4, inheritedLines);
                Assert.Single(canvas.Children.OfType<Border>(), box => Equals(box.Tag, "Hidden node marker"));
                var handler = Box("first").GetVisualDescendants().OfType<TextBlock>()
                    .Single(port => port.Tag is EventConnection edge && edge.Handler == "OnChild");
                Assert.Contains("inherited", handler.Text);
                var disconnectHandler = Assert.Single(handler.ContextMenu.Items.OfType<MenuItem>());
                Assert.False(disconnectHandler.IsEnabled);
                disconnectHandler.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
                Assert.Equal(4, child.EventGraph.Connections.Count);
                var hiddenHandler = Box("first").GetVisualDescendants().OfType<TextBlock>()
                    .Single(port => port.Tag is EventConnection edge && edge.Handler == "OnHidden");
                Assert.False(Assert.Single(hiddenHandler.ContextMenu.Items.OfType<MenuItem>()).IsEnabled);

                var input = Box("first/visible").GetVisualDescendants().OfType<TextBlock>()
                    .Single(port => port.Tag is EventInputDefinition definition && definition.Name == "Receive");
                Assert.Contains(Box("first").GetVisualDescendants().OfType<TextBlock>(), port => Equals(port.Tag, "Pulse"));
                Assert.Contains(Box("first/visible").GetVisualDescendants().OfType<TextBlock>(), port => Equals(port.Tag, "Pulse"));
                Assert.False(Assert.Single(input.ContextMenu.Items.OfType<MenuItem>()).IsEnabled);
                var connect = typeof(GraphPanel).GetMethod("Connect", BindingFlags.Instance | BindingFlags.NonPublic);
                connect.Invoke(panel, new object[] { "first", "Pulse:" + typeof(EventSystemTests.Ping).FullName, "first/visible", "Receive" });
                Assert.Single(root.EventGraph.Connections);
                input = Box("first/visible").GetVisualDescendants().OfType<TextBlock>()
                    .Single(port => port.Tag is EventInputDefinition definition && definition.Name == "Receive");
                var disconnectInput = Assert.Single(input.ContextMenu.Items.OfType<MenuItem>());
                Assert.True(disconnectInput.IsEnabled);
                disconnectInput.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
                Assert.Empty(root.EventGraph.Connections);
                Assert.Equal(4, child.EventGraph.Connections.Count);
                Assert.Equal(4, canvas.Children.OfType<Avalonia.Controls.Shapes.Path>().Count(line => line.StrokeDashArray?.Count > 0));

                useDefinition = true;
                definition.EventGraph.Connections.RemoveAt(0);
                hooks.Shoot(new ComponentIconChangedHook { Project = project, Component = definition });
                Assert.Equal(3, canvas.Children.OfType<Avalonia.Controls.Shapes.Path>().Count(line => line.StrokeDashArray?.Count > 0));
                Assert.Equal(4, child.EventGraph.Connections.Count);
                useDefinition = false;
                hooks.Shoot(new ComponentIconChangedHook { Project = project, Component = definition });

                var saved = System.Text.Json.JsonSerializer.Deserialize<EventGraph>(
                    System.Text.Json.JsonSerializer.Serialize(root.EventGraph));
                Assert.Equal("first", Assert.Single(saved.Groups, item => item.Id == group.Id).ImportedComponentKey);
                Assert.Equal(self.X, saved.GetNode("first").X);
                var second = Child("second");
                componentModel.AddExisting(project, root, second);
                Assert.Single(root.EventGraph.Groups, item => item.ImportedComponentKey == "second");
                Assert.NotEqual(root.EventGraph.GetNode("first").X, root.EventGraph.GetNode("second").X);
                var automatic = Child("automatic");
                automatic.EventGraph.Nodes.Clear();
                automatic.EventGraph.Groups.Clear();
                componentModel.AddExisting(project, root, automatic);
                Assert.Equal(330, root.EventGraph.GetNode("automatic/visible").X.Value -
                    root.EventGraph.GetNode("automatic").X.Value);
                var privateOnly = Child("private-only");
                privateOnly.Children[0].Public = false;
                componentModel.AddExisting(project, root, privateOnly);
                Assert.DoesNotContain(root.EventGraph.Groups, item => item.ImportedComponentKey == "private-only");

                componentModel.Remove(project, child);
                Assert.DoesNotContain(canvas.Children.OfType<Border>(), box => box.Tag is EventGraphGroup item && item.Id == group.Id);
                componentModel.AddExisting(project, root, child);
                Assert.Single(root.EventGraph.Groups, item => item.ImportedComponentKey == "first");
                Assert.Contains(canvas.Children.OfType<Border>(), box => box.Tag is EventGraphGroup item && item.Id == group.Id);
                root.EventGraph.Groups.Single(item => item.ImportedComponentKey == "second").Nodes.Remove("second");
                root.EventGraph.Groups.Single(item => item.Id == group.Id).Nodes.Add("second");
                componentModel.Remove(project, child);
                Assert.Contains(canvas.Children.OfType<Border>(), box => box.Tag is EventGraphGroup item && item.Id == group.Id);
            }
            finally { window.Close(); }
        });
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
            using var panel = new GraphPanel(project, resources);
            var graphToolbar = panel.CreateToolbarControl();
            Assert.Equal(new[] { "AddGroupButton", "AddPassThroughButton", "AddAndRepeaterButton", "AddOrRepeaterButton", "AddConditionRepeaterButton" },
                graphToolbar.Children.OfType<Button>().Select(button => button.Name));
            Assert.True(graphToolbar.Children.OfType<Button>().Single(button => button.Name == "AddConditionRepeaterButton").IsEnabled);
            Assert.All(graphToolbar.Children.OfType<Button>(), button =>
            {
                Assert.IsType<PathIcon>(button.Content);
                Assert.False(string.IsNullOrWhiteSpace(ToolTip.GetTip(button) as string));
            });
            Application.Current.Styles.Add(new Avalonia.Themes.Fluent.FluentTheme());
            var window = new Window { Width = 1300, Height = 800, Content = panel };
            window.Show();
            window.UpdateLayout();
            try
            {
                var canvas = panel.FindControl<Canvas>("GraphCanvas");
                Border Box(string key) => canvas.Children.OfType<Border>().Single(box => Equals(box.Tag, key));
                List<string> Ports(string key) => Box(key).GetVisualDescendants().OfType<TextBlock>()
                    .Select(block => block.Tag).OfType<string>().ToList();
                Assert.False(panel.FindControl<Border>("ValidationOverlay").IsVisible);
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
                foreach (var (buttonName, kind) in new[]
                {
                    ("AddPassThroughButton", EventRepeaterKind.PassThrough),
                    ("AddAndRepeaterButton", EventRepeaterKind.And),
                    ("AddOrRepeaterButton", EventRepeaterKind.Or)
                })
                    graphToolbar.Children.OfType<Button>().Single(button => button.Name == buttonName)
                        .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                Assert.Equal(new[] { EventRepeaterKind.PassThrough, EventRepeaterKind.And, EventRepeaterKind.Or },
                    root.EventGraph.Nodes.Where(node => node.Repeater.HasValue).Select(node => node.Repeater.Value));
                var andKey = root.EventGraph.Nodes.Single(node => node.Repeater == EventRepeaterKind.And).Key;
                Button OutputButton(string key) => Box(key).GetVisualDescendants().OfType<Button>()
                    .Single(button => Equals(button.Tag, "Change repeater output"));
                foreach (var repeater in root.EventGraph.Nodes.Where(node => node.Repeater.HasValue))
                {
                    var button = OutputButton(repeater.Key);
                    Assert.True(button.IsEnabled);
                    Assert.Equal("Change repeater output event", ToolTip.GetTip(button));
                    Assert.Equal(repeater.Repeater == EventRepeaterKind.PassThrough
                            ? new[] { "Triggering event", "New TypeOEvent", "Input In" }
                            : new[] { "Triggering event", "New TypeOEvent", "Input A", "Input B" },
                        button.ContextMenu.Items.OfType<MenuItem>().Select(item => item.Header));
                }
                root.ReadOnly = true;
                hooks.Shoot(new OpenComponentHook { Project = project, Component = root });
                Assert.All(root.EventGraph.Nodes.Where(node => node.Repeater.HasValue),
                    repeater => Assert.False(OutputButton(repeater.Key).IsEnabled));
                root.ReadOnly = false;
                hooks.Shoot(new OpenComponentHook { Project = project, Component = root });

                var orKey = root.EventGraph.Nodes.Single(node => node.Repeater == EventRepeaterKind.Or).Key;
                window.UpdateLayout();
                var orButton = OutputButton(orKey);
                var buttonPoint = orButton.TranslatePoint(new Point(orButton.Bounds.Width / 2, orButton.Bounds.Height / 2), window).Value;
                var orPosition = (Canvas.GetLeft(Box(orKey)), Canvas.GetTop(Box(orKey)));
                window.MouseMove(buttonPoint, RawInputModifiers.None);
                window.MouseDown(buttonPoint, MouseButton.Left, RawInputModifiers.None);
                window.MouseUp(buttonPoint, MouseButton.Left, RawInputModifiers.None);
                Assert.True(orButton.ContextMenu.IsOpen);
                Assert.Equal(orPosition, (Canvas.GetLeft(Box(orKey)), Canvas.GetTop(Box(orKey))));
                orButton.ContextMenu.Close();

                MenuItem OutputChoice(string label)
                {
                    var header = Box(andKey).GetVisualDescendants().OfType<Border>()
                        .Single(border => border.ContextMenu?.Items.OfType<MenuItem>()
                            .Any(item => Equals(item.Header, "Output event")) == true);
                    return header.ContextMenu.Items.OfType<MenuItem>().Single(item => Equals(item.Header, "Output event"))
                        .Items.OfType<MenuItem>().Single(item => Equals(item.Header, label));
                }
                var andButton = OutputButton(andKey);
                andButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                Assert.True(andButton.ContextMenu.IsOpen);
                andButton.ContextMenu.Items.OfType<MenuItem>().Single(item => Equals(item.Header, "Input A"))
                    .RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
                Assert.Equal("A", root.EventGraph.GetNode(andKey).RepeaterOutput);
                Assert.True(OutputButton(andKey).ContextMenu.Items.OfType<MenuItem>()
                    .Single(item => Equals(item.Header, "Input A")).IsChecked);
                Assert.True(history.Undo());
                Assert.Null(root.EventGraph.GetNode(andKey).RepeaterOutput);
                Assert.True(history.Redo());
                Assert.Equal("A", root.EventGraph.GetNode(andKey).RepeaterOutput);
                var connect = typeof(GraphPanel).GetMethod("Connect", BindingFlags.Instance | BindingFlags.NonPublic);
                connect.Invoke(panel, new object[] { "", "Pulse:" + typeof(EventSystemTests.Ping).FullName, andKey, "A" });
                connect.Invoke(panel, new object[] { "", "GenericPulse:" + typeof(GenericGraphEvent<int>).FullName, andKey, "B" });
                Assert.Equal(2, root.EventGraph.Connections.Count);
                connect.Invoke(panel, new object[] { andKey, "Output:" + typeof(EventSystemTests.Ping).FullName, "", "Receive" });
                Assert.Equal(3, root.EventGraph.Connections.Count);
                OutputChoice("New TypeOEvent").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
                Assert.Equal("A", root.EventGraph.GetNode(andKey).RepeaterOutput);
                Assert.Contains("Disconnect", panel.FindControl<TextBlock>("ValidationMessage").Text);
                Assert.True(history.Undo());
                Assert.True(history.Undo());
                Assert.True(history.Undo());
                Assert.True(history.Undo());
                Assert.Null(root.EventGraph.GetNode(andKey).RepeaterOutput);
                Assert.True(history.Undo());
                Assert.Equal(2, root.EventGraph.Nodes.Count(node => node.Repeater.HasValue));
                Assert.True(history.Redo());
                Assert.Equal(3, root.EventGraph.Nodes.Count(node => node.Repeater.HasValue));
                Assert.True(history.Undo());
                Assert.True(history.Undo());
                Assert.True(history.Undo());
                Assert.True(root.EventGraph.IsEmpty);
                var other = Definition("Other");
                hooks.Shoot(new OpenComponentHook { Project = project, Component = other });
                Assert.True(graphToolbar.IsEnabled);
                Assert.Equal(2, canvas.Children.OfType<Border>().Count());
                Assert.Equal(globalPorts, Ports(EventGraph.GlobalKey));
                Assert.True(other.EventGraph.IsEmpty);
                Assert.Null(Box(EventGraph.GlobalKey).ContextMenu);
                other.ReadOnly = true;
                hooks.Shoot(new OpenComponentHook { Project = project, Component = other });
                Assert.False(graphToolbar.IsEnabled);
                other.ReadOnly = false;
                hooks.Shoot(new OpenComponentHook { Project = project, Component = other });
                Assert.True(graphToolbar.IsEnabled);
                hooks.Shoot(new CloseComponentHook { Project = project, Component = other });
                Assert.False(graphToolbar.IsEnabled);
                window.UpdateLayout();
                var viewport = panel.FindControl<Border>("GraphViewport");
                var overlay = panel.FindControl<Border>("ValidationOverlay");
                Assert.Equal(panel.Bounds.Size, viewport.Bounds.Size);
                Assert.True(overlay.IsVisible);
                Assert.False(overlay.IsHitTestVisible);
                Assert.Contains("Open a component", panel.FindControl<TextBlock>("ValidationMessage").Text);
                var overlayCenter = overlay.TranslatePoint(new Point(overlay.Bounds.Width / 2, overlay.Bounds.Height / 2), viewport);
                Assert.True(overlayCenter.HasValue && new Rect(viewport.Bounds.Size).Contains(overlayCenter.Value));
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

    private sealed class AliasTestTemplate : TypeD.Components.ComponentTemplate<EntityCode>, IGameServiceTemplate, IServiceEventFilter
    {
        public override void ChildrenFilter(TypeD.Helpers.FilterHelper filter) => filter.ExcludeAll = true;
        public IEnumerable<string> GetInitializationCode(Component component, string serviceExpression) => Array.Empty<string>();
        public bool SupportsAliasFilter(string signalName) => signalName is "Pulse" or "OtherPulse";
        public IEnumerable<string> GetAliases(Component component) => new[] { "Jump", "Fire" };
        public string AliasFilterCode(string signalName, string serviceExpression, string eventExpression, string alias) => "true";
    }

    private static T Proxy<T>(Func<MethodInfo, object[], object> callback) where T : class
    {
        var proxy = DispatchProxy.Create<T, ComponentCreationTests.CallbackProxy>();
        ((ComponentCreationTests.CallbackProxy)(object)proxy).Callback = callback;
        return proxy;
    }
}

public class InstanceTimelineEntity : Entity, IAnimationPlayer
{
    protected virtual void InternalInitialize() { }
    public AnimationClip Clip { get; set; } = new();
    public void PrepareAnimation() { }
    public void SetPreviewFrame(int? frame) { }
    public void EmitPreviewEvents(IReadOnlyList<string> names)
    {
        foreach (var name in names) Events.GetOrCreateLocalSignal<TypeOEvent>(name).Emit(new TypeOEvent());
    }
}

public class PreviewSoundEntity : Entity
{
    public int Plays { get; private set; }
    [TypeOEventHandler]
    public void Play() => Plays++;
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

public class RepeaterGraphEntity : SignalGraphEntity
{
    public int PassCalls { get; private set; }
    public int AndCalls { get; private set; }
    public int OrCalls { get; private set; }

    [TypeOEventHandler("Pass")]
    public void OnPass(EventSystemTests.Ping evt) => PassCalls++;

    [TypeOEventHandler("And")]
    public void OnAnd(EventSystemTests.Ping evt) => AndCalls++;

    [TypeOEventHandler("Or")]
    public void OnOr(EventSystemTests.Ping evt) => OrCalls++;
}

public class MixedRepeaterGraphEntity : SignalGraphEntity
{
    public List<TypeOEvent> PassEvents { get; } = new();
    public List<EventSystemTests.Ping> AndEvents { get; } = new();
    public List<TypeOEvent> OrEvents { get; } = new();
    public List<TypeOEvent> BasicEvents { get; } = new();
    public List<TypeOEvent> LegacyEvents { get; } = new();

    [TypeOEventHandler] public void CapturePass(TypeOEvent evt) => PassEvents.Add(evt);
    [TypeOEventHandler] public void CaptureAnd(EventSystemTests.Ping evt) => AndEvents.Add(evt);
    [TypeOEventHandler] public void CaptureOr(TypeOEvent evt) => OrEvents.Add(evt);
    [TypeOEventHandler] public void CaptureBasic(TypeOEvent evt) => BasicEvents.Add(evt);
    [TypeOEventHandler] public void CaptureLegacy(TypeOEvent evt) => LegacyEvents.Add(evt);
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

public class SignalGraphLogic : TypeOEngine.Typedeaf.Core.Logic
{
    public int ReceiveCalls { get; private set; }

    protected override void Initialize() { }
    protected override void Cleanup() { }

    [TypeOEvent]
    public EventSignal<EventSystemTests.Ping> Pulse { get; private set; }

    [TypeOEventHandler]
    public void Receive(EventSystemTests.Ping evt) => ReceiveCalls++;

    public override void Update(double dt) { }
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
