using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using TypeD.Helpers;
using TypeD.Commands;
using TypeD.Models.Data;
using TypeD.Models.Data.PropertyDefinitions;
using TypeD.Models.Data.Hooks;
using TypeD.Models.Data.SaveContexts;
using TypeD.Models.Interfaces;
using TypeD.Models.Providers.Interfaces;
using TypeD.View;
using TypeD.View.TreeNodes;
using TypeD.ViewModel;
using TypeDCore.Components;
using TypeDCore.Code.Entity;
using TypeDCore.Code.EntityData;
using TypeDCore.Models.Data.Hooks;
using TypeDCore.Models.Data.SettingContexts;
using TypeDCore.Models.Data.PropertyDefinitions;
using TypeDCore.Models.Interfaces;
using TypeDCore.View.Panels;
using TypeOEngine.Typedeaf.Core.Common;
using TypeOEngine.Typedeaf.Core.Entities.Interfaces;
using TypeOEngine.Typedeaf.Core.Interfaces;

namespace TypeOCoreTest;

[Collection("EditorStaticResources")]
public class ComponentCreationTests
{
    [Fact]
    public void UncompiledComponent_ExtractsPropertiesFromItsNearestLoadedBase()
    {
        var initializerType = typeof(CoreComponent).Assembly.GetType("TypeDCore.TypeDCoreInitializer", true);
        var initializer = Activator.CreateInstance(initializerType, true);
        var runtime = CoreComponent.SceneComponent();
        var inherited = new Component { ClassName = "UncompiledBase", Namespace = "UnbuiltGame", BaseInheritedComponent = runtime };
        var component = new Component { ClassName = "Imported", Namespace = "UnbuiltGame", BaseInheritedComponent = inherited };
        var model = Activator.CreateInstance(typeof(Component).Assembly.GetType("TypeD.Models.ComponentModel", true));
        initializerType.GetProperty("ComponentModel", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(initializer, model);
        var provider = DispatchProxy.Create<IComponentProvider, CallbackProxy>();
        ((CallbackProxy)provider).Callback = (_, args) =>
            Equals(args[1], runtime.FullName) ? runtime : null;
        initializerType.GetProperty("ComponentProvider", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(initializer, provider);
        var properties = DispatchProxy.Create<IPropertyModel, CallbackProxy>();
        ((CallbackProxy)properties).Callback = (_, _) => null;
        initializerType.GetProperty("PropertyModel", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(initializer, properties);
        var hook = new ExtractPropertiesHook(component);
        initializerType.GetMethod("ExtractProperties").Invoke(initializer, new object[] { hook });
        Assert.Contains(hook.Properties, property => property.Name == "ID" && property.Type == typeof(string) && property.ReadOnly);
        var color = Assert.Single(hook.Properties, property => property.Name == "ClearColor");
        Assert.Same(runtime, color.FromComponent);
    }

    [Fact]
    public void LogicCreation_OffersLogicRootAndDefaultNamespace()
    {
        var root = CoreComponent.LogicComponent();
        var type = typeof(CoreComponent).Assembly.GetType("TypeDCore.ViewModel.Dialogs.Project.CreateComponentTypeViewModel", true);
        var view = Activator.CreateInstance(type, new object[] { null, MakeProject(), null, root });

        Assert.Equal(root.FullName, ((Component)type.GetProperty("SelectedRoot").GetValue(view)).FullName);
        Assert.Equal("Game.Logics", type.GetProperty("ComponentNamespace").GetValue(view));
        var derived = new Component { BaseInheritedComponent = root };
        Assert.Equal("logic.png", derived.ResolvedIcon);
        derived.Icon = "custom.png";
        Assert.Equal("custom.png", derived.ResolvedIcon);
        type.GetProperty("ComponentName").SetValue(view, "Movement");
        Assert.True((bool)type.GetMethod("Validate").Invoke(view, null));
    }

    [Fact]
    public void LogicCode_GeneratesCompilableBaseDerivedAndChildLogic()
    {
        var logic = new Component { Namespace = "Game", ClassName = "Movement", BaseInheritedComponent = CoreComponent.LogicComponent() };
        logic.Properties.Add(new Property { Name = "Pause", Type = typeof(bool), Value = true });
        var derived = new Component { Namespace = "Game", ClassName = "FastMovement", BaseInheritedComponent = logic };
        var actor = new Component { Namespace = "Game", ClassName = "Actor", BaseInheritedComponent = CoreComponent.EntityComponent() };
        var child = new Component { Namespace = derived.Namespace, ClassName = derived.ClassName, BaseInheritedComponent = derived, Public = true };
        child.Properties.Add(new Property { Name = "Pause", Type = typeof(bool), Value = true });
        actor.Children.Add(child);
        var scene = new Component { Namespace = "Game", ClassName = "Level", BaseInheritedComponent = CoreComponent.SceneComponent() };
        scene.Children.Add(new Component { Namespace = logic.Namespace, ClassName = logic.ClassName, BaseInheritedComponent = logic, Public = true });
        var (source, generated) = new TestLogicCode(logic).GenerateForTest();
        var (derivedSource, derivedGenerated) = new TestLogicCode(derived).GenerateForTest();
        var (actorSource, actorGenerated) = new TestEntityCode(actor).GenerateForTest();
        var (sceneSource, sceneGenerated) = new TestSceneCode(scene).GenerateForTest();

        Assert.Contains("public override void Update(double dt)", source);
        Assert.DoesNotContain("base.Update(dt);", source);
        Assert.Contains("base.Update(dt);", derivedSource);
        Assert.DoesNotContain("base.Initialize();", generated);
        Assert.Contains("Pause = true;", generated);
        Assert.Contains("InternalInitialize();", generated);
        Assert.Contains("base.Initialize();", derivedGenerated);
        Assert.DoesNotContain("InternalInitialize();", derivedGenerated);
        Assert.Contains($"this.FastMovement = this.Logics.Create<Game.FastMovement>(id: \"{child.ID}\");", actorGenerated);
        Assert.Contains("this.FastMovement.Pause = true;", actorGenerated);
        Assert.Contains("public Game.FastMovement FastMovement", actorGenerated);
        Assert.Contains("this.Logics.Create<Game.Movement>(id:", sceneGenerated);

        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES"))
            .Split(Path.PathSeparator).Select(path => MetadataReference.CreateFromFile(path))
            .Append(MetadataReference.CreateFromFile(typeof(TypeOEngine.Typedeaf.Core.Logic).Assembly.Location));
        var compilation = CSharpCompilation.Create("GeneratedLogicCompatibility",
            new[] { source, generated, derivedSource, derivedGenerated, actorSource, actorGenerated, sceneSource, sceneGenerated }
                .Select(text => CSharpSyntaxTree.ParseText(text)),
            references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var assembly = new MemoryStream();
        var result = compilation.Emit(assembly);
        Assert.True(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
    }

    [Fact]
    public void EditComponent_LoadsExistingFieldsAndRejectsInheritanceCycles()
    {
        var root = CoreComponent.EntityComponent();
        var project = MakeProject();
        var component = new Component
        {
            Namespace = "Game.Entities",
            ClassName = "Actor",
            BaseInheritedComponent = root,
            Icon = "actor.png",
            Interfaces = new List<Type> { typeof(IUpdatable) },
            CustomProperties = new List<CustomProperty>
            {
                new() { Name = "Health", TypeName = typeof(int).FullName, DefaultValue = 10 }
            }
        };
        var derived = new Component { Namespace = "Game", ClassName = "Enemy", BaseInheritedComponent = component };
        project.ComponentTree.AddNode(component.ClassName, component.FullName, component);
        project.ComponentTree.AddNode(derived.ClassName, derived.FullName, derived);
        var type = typeof(CoreComponent).Assembly.GetType("TypeDCore.ViewModel.Dialogs.Project.CreateComponentTypeViewModel", true);
        var view = Activator.CreateInstance(type, new object[]
            { null, project, component.Namespace, root, new[] { derived }, new Dictionary<string, string>() });
        object Get(string name) => type.GetProperty(name).GetValue(view);
        type.GetMethod("InitializeForEditing").Invoke(view, new object[] { component });

        Assert.Equal("Actor", Get("ComponentName"));
        Assert.Equal("Game.Entities", Get("ComponentNamespace"));
        Assert.Equal("actor.png", Get("IconName"));
        Assert.Equal(true, Get("ComponentUpdatable"));
        Assert.Equal(false, Get("ComponentDrawable"));
        Assert.NotSame(component.CustomProperties[0], Assert.Single((IReadOnlyList<CustomProperty>)Get("CustomProperties")));
        Assert.True((bool)type.GetMethod("Validate").Invoke(view, null));
        Assert.DoesNotContain(derived.FullName, (IReadOnlyList<string>)Get("BaseTypeSuggestions"));
        type.GetMethod("OnParentComponentSet").Invoke(view, new object[] { derived });
        Assert.False((bool)type.GetMethod("Validate").Invoke(view, null));
        Assert.Contains("cannot inherit", (string)Get("ValidationError"));
    }

    [Fact]
    public void EditComponent_ChangesOnlyDefinitionAndSupportsFileUndo()
    {
        var parent = CoreComponent.EntityComponent();
        var json = JsonSerializer.Serialize(new
        {
            ClassName = "Actor",
            Namespace = "Game",
            BaseInheritedComponent = parent.FullName,
            TemplateClass = parent.Template.GetType().FullName,
            Icon = "old.png",
            Interfaces = new[] { typeof(IDrawable).FullName, "Game.IOther" },
            Children = new[] { new { ID = "child", FullName = "Game.Child" } },
            Properties = new[] { new { Name = "Speed", Value = 12 } },
            CustomProperties = Array.Empty<object>(),
            Extra = "unchanged"
        });
        var helper = typeof(CoreComponent).Assembly.GetType("TypeDCore.Commands.ComponentDefinitionEdit", true);
        var update = helper.GetMethod("Update", BindingFlags.Static | BindingFlags.NonPublic);
        var write = helper.GetMethod("Write", BindingFlags.Static | BindingFlags.NonPublic);
        var properties = new[] { new CustomProperty { Name = "Health", TypeName = typeof(int).FullName, DefaultValue = 5 } };
        var edited = (string)update.Invoke(null, new object[]
            { json, "Hero", "Game.Characters", parent, "hero.png", true, false, properties });
        using (var document = JsonDocument.Parse(edited))
        {
            var root = document.RootElement;
            Assert.Equal("Hero", root.GetProperty("ClassName").GetString());
            Assert.Equal("Game.Characters", root.GetProperty("Namespace").GetString());
            Assert.Equal(parent.FullName, root.GetProperty("BaseInheritedComponent").GetString());
            Assert.Equal("hero.png", root.GetProperty("Icon").GetString());
            Assert.Equal(new[] { "Game.IOther", typeof(IUpdatable).FullName },
                root.GetProperty("Interfaces").EnumerateArray().Select(value => value.GetString()));
            Assert.Equal("Health", root.GetProperty("CustomProperties")[0].GetProperty("Name").GetString());
            Assert.Equal(12, root.GetProperty("Properties")[0].GetProperty("Value").GetInt32());
            Assert.Equal("Game.Child", root.GetProperty("Children")[0].GetProperty("FullName").GetString());
            Assert.Equal("unchanged", root.GetProperty("Extra").GetString());
        }
        var scene = CoreComponent.SceneComponent();
        var sceneJson = (string)update.Invoke(null, new object[]
            { json, "Level", "Game", scene, null, true, true, Array.Empty<CustomProperty>() });
        using (var document = JsonDocument.Parse(sceneJson))
        {
            var root = document.RootElement;
            Assert.Equal(scene.FullName, root.GetProperty("BaseInheritedComponent").GetString());
            Assert.Equal(scene.Template.GetType().FullName, root.GetProperty("TemplateClass").GetString());
            Assert.Equal(JsonValueKind.Null, root.GetProperty("Icon").ValueKind);
            Assert.Equal(new[] { "Game.IOther" },
                root.GetProperty("Interfaces").EnumerateArray().Select(value => value.GetString()));
        }
        var inheritedParent = new Component
        {
            Namespace = "Game",
            ClassName = "BaseActor",
            BaseInheritedComponent = parent,
            Template = parent.Template,
            Interfaces = new List<Type> { typeof(IUpdatable) }
        };
        var inheritedJson = (string)update.Invoke(null, new object[]
            { json, "Actor", "Game", inheritedParent, null, true, false, Array.Empty<CustomProperty>() });
        using (var document = JsonDocument.Parse(inheritedJson))
            Assert.Equal(new[] { "Game.IOther" },
                document.RootElement.GetProperty("Interfaces").EnumerateArray().Select(value => value.GetString()));

        var directory = Path.Combine(Path.GetTempPath(), "typeo-edit-" + Guid.NewGuid());
        Directory.CreateDirectory(directory);
        try
        {
            var oldPath = Path.Combine(directory, "Actor.component");
            var newPath = Path.Combine(directory, "Hero.component");
            var userCode = Path.Combine(directory, "Actor.cs");
            var generatedCode = Path.Combine(directory, "Actor.typed.cs");
            var dependent = Path.Combine(directory, "Enemy.component");
            File.WriteAllText(oldPath, json);
            File.WriteAllText(userCode, "user code");
            File.WriteAllText(generatedCode, "generated code");
            File.WriteAllText(dependent, "dependent component");
            write.Invoke(null, new object[] { oldPath, newPath, json, edited });
            Assert.False(File.Exists(oldPath));
            Assert.Equal(edited, File.ReadAllText(newPath));
            Assert.Equal("user code", File.ReadAllText(userCode));
            Assert.Equal("generated code", File.ReadAllText(generatedCode));
            Assert.Equal("dependent component", File.ReadAllText(dependent));
            write.Invoke(null, new object[] { newPath, oldPath, edited, json });
            Assert.Equal(json, File.ReadAllText(oldPath));
            Assert.False(File.Exists(newPath));
            File.WriteAllText(newPath, "existing");
            Assert.Throws<TargetInvocationException>(() => write.Invoke(null, new object[] { oldPath, newPath, json, edited }));
            Assert.Equal(json, File.ReadAllText(oldPath));
            Assert.Equal("existing", File.ReadAllText(newPath));
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void DraftProperties_ShowInheritedAndRejectConflictsAfterChangingBase()
    {
        var root = CoreComponent.EntityComponent();
        var parent = new Component { Namespace = "Game", ClassName = "Actor", BaseInheritedComponent = root };
        var visible = new CustomProperty { Name = "Health", Access = CustomPropertyAccess.Public };
        var protectedProperty = new CustomProperty { Name = "Speed", Access = CustomPropertyAccess.Protected };
        var hidden = new CustomProperty { Name = "Secret", Access = CustomPropertyAccess.Private };
        parent.CustomProperties.AddRange(new[] { visible, protectedProperty, hidden });
        var alternate = new Component { Namespace = "Game", ClassName = "Other", BaseInheritedComponent = root };
        var type = typeof(CoreComponent).Assembly.GetType("TypeDCore.ViewModel.Dialogs.Project.CreateComponentTypeViewModel", true);
        var view = Activator.CreateInstance(type, new object[] { null, MakeProject(), null, parent, new[] { parent, alternate }, new Dictionary<string, string>() });
        object Get(string name) => type.GetProperty(name).GetValue(view);
        void Set(string name, object value) => type.GetProperty(name).SetValue(view, value);
        var rows = ((System.Collections.IEnumerable)Get("PropertyRows")).Cast<object>().ToList();
        Assert.Equal(2, rows.Count);
        Assert.All(rows, row => Assert.True((bool)row.GetType().GetProperty("IsInherited").GetValue(row)));
        Assert.Equal(" (inherited from Game.Actor)", rows[0].GetType().GetProperty("InheritedFrom").GetValue(rows[0]));
        Assert.DoesNotContain("inherited", (string)rows[0].GetType().GetProperty("Details").GetValue(rows[0]));
        Set("SelectedProperty", rows[0]);
        Assert.Equal(false, Get("CanEditProperty"));
        var taken = (HashSet<string>)type.GetMethod("TakenPropertyNames").Invoke(view, new object[] { null, Array.Empty<string>() });
        Assert.Contains("Secret", taken);

        Set("ComponentName", "Enemy");
        var draft = new CustomProperty { Name = "Damage", TypeName = typeof(int).FullName, DefaultValue = 7 };
        type.GetMethod("AddProperty").Invoke(view, new object[] { draft, typeof(int), true });
        var draftRow = ((System.Collections.IEnumerable)Get("PropertyRows")).Cast<object>().Last();
        Assert.Equal("", draftRow.GetType().GetProperty("InheritedFrom").GetValue(draftRow));
        var edited = new CustomProperty { Name = "Power", TypeName = typeof(int).FullName, DefaultValue = 8 };
        type.GetMethod("ReplaceProperty").Invoke(view, new object[] { draft, edited, typeof(int) });
        Assert.Equal("Power", Assert.Single((IReadOnlyList<CustomProperty>)Get("CustomProperties")).Name);
        Assert.Empty(alternate.CustomProperties);
        type.GetMethod("OnParentComponentSet").Invoke(view, new object[] { alternate });
        Assert.Single(((System.Collections.IEnumerable)Get("PropertyRows")).Cast<object>());
        Assert.True((bool)type.GetMethod("Validate").Invoke(view, null));
        Assert.False((bool)type.GetMethod("ValidatePropertyNames").Invoke(view, new object[] { new[] { "Power" } }));
        Assert.Contains("Power", (string)Get("ValidationError"));
        Set("ComponentName", "Power");
        Assert.False((bool)type.GetMethod("Validate").Invoke(view, null));
        Set("ComponentName", "Enemy");
        parent.CustomProperties.Add(new CustomProperty { Name = "Power" });
        type.GetMethod("OnParentComponentSet").Invoke(view, new object[] { parent });
        Assert.False((bool)type.GetMethod("Validate").Invoke(view, null));
        Assert.Contains("Power", (string)Get("ValidationError"));
        type.GetMethod("RemoveProperty").Invoke(view, new object[] { edited });
        Assert.Empty((IReadOnlyList<CustomProperty>)Get("CustomProperties"));
        Assert.Null(Get("PropertyPreference"));
        Assert.True((bool)type.GetMethod("Validate").Invoke(view, null));
        Assert.DoesNotContain(edited, parent.CustomProperties);
    }

    [Fact]
    public void EditCustomProperty_RenameAppearsInGeneratedTypeDCode()
    {
        var owner = new Component
        {
            Namespace = "Game",
            ClassName = "Actor",
            BaseInheritedComponent = CoreComponent.EntityComponent()
        };
        var original = new CustomProperty
        {
            Name = "Health",
            TypeName = typeof(int).FullName,
            DefaultValue = 100
        };
        owner.CustomProperties.Add(original);
        owner.Properties.Add(new Property
        {
            Name = original.Name,
            Type = typeof(int),
            Value = original.DefaultValue,
            DeclaringTypeName = owner.FullName
        });
        var replacement = new CustomProperty(original) { Name = "HitPoints" };
        var planType = typeof(CoreComponent).Assembly.GetType("TypeDCore.Commands.EditCustomPropertyPlan", true);
        var plan = Activator.CreateInstance(planType,
            new object[] { new[] { owner }, owner.FullName, original, replacement, typeof(int) });

        planType.GetMethod("Apply").Invoke(plan, null);
        var generated = new TestEntityCode(owner).GenerateForTest().Generated;

        Assert.Equal("HitPoints", Assert.Single(owner.CustomProperties).Name);
        Assert.Contains("int HitPoints", generated);
        Assert.DoesNotContain("int Health", generated);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Creation_PassesTypedDraftsToHookAndRecreatesThemOnRedo(bool logic)
    {
        var root = logic ? CoreComponent.LogicComponent() : CoreComponent.EntityComponent();
        var vector = new Vec2(3.5, -2);
        var property = new CustomProperty { Name = "Offset", TypeName = typeof(Vec2).FullName, DefaultValue = vector, Group = "Stats" };
        var secret = new CustomProperty { Name = "Secret", TypeName = typeof(int).FullName, DefaultValue = 42, Access = CustomPropertyAccess.Private };
        var options = new ComponentCreationOptions
        {
            Name = "Actor", Namespace = "Game", ParentComponent = root, BaseType = root.FullName,
            CustomProperties = new List<CustomProperty> { property, secret },
            PropertyPreference = (property, typeof(Vec2), true)
        };
        var dialog = DispatchProxy.Create<IEditorDialogModel, CallbackProxy>();
        ((CallbackProxy)dialog).Callback = (_, _) => Task.FromResult(options);
        var properties = DispatchProxy.Create<IPropertyModel, CallbackProxy>();
        ((CallbackProxy)properties).Callback = (_, _) => new IPropertyDefinition[] { new Int32PropertyDefinition(), new Vec2PropertyDefinition() };
        var created = new List<Component>();
        var model = DispatchProxy.Create<ITypeDCoreProjectModel, CallbackProxy>();
        ((CallbackProxy)model).Callback = (_, args) =>
        {
            var component = new Component { Namespace = "Game", ClassName = "Actor", CustomProperties = (List<CustomProperty>)args[^1] };
            created.Add(component);
            return component;
        };
        var provider = DispatchProxy.Create<IComponentProvider, CallbackProxy>();
        ((CallbackProxy)provider).Callback = (_, _) => null;
        var hooks = (IHookModel)Activator.CreateInstance(typeof(Component).Assembly.GetType("TypeD.Models.HookModel", true));
        hooks.AddHook<CreateComponentHook>(hook =>
        {
            Assert.Equal(2, hook.CreateComponentDTO.CustomProperties.Count);
            Assert.Equal(vector, Assert.IsType<Vec2>(hook.CreateComponentDTO.CustomProperties[0].DefaultValue));
        });
        var history = (ICommandHistoryModel)Activator.CreateInstance(typeof(Component).Assembly.GetType("TypeD.Models.CommandHistoryModel", true));
        var componentSettings = new ComponentCreationSettingContext();
        var propertySettings = new PropertyCreationSettingContext();
        var settings = DispatchProxy.Create<ISettingModel, CallbackProxy>();
        ((CallbackProxy)settings).Callback = (method, _) =>
        {
            if (method.Name == nameof(ISettingModel.SetContext)) return null;
            return method.GetGenericArguments()[0] == typeof(ComponentCreationSettingContext) ? componentSettings : propertySettings;
        };
        var resources = DispatchProxy.Create<IResourceModel, CallbackProxy>();
        ((CallbackProxy)resources).Callback = (method, _) =>
        {
            var service = method.GetGenericArguments()[0];
            if (service == typeof(IEditorDialogModel)) return dialog;
            if (service == typeof(IPropertyModel)) return properties;
            if (service == typeof(ITypeDCoreProjectModel)) return model;
            if (service == typeof(IComponentProvider)) return provider;
            if (service == typeof(IHookModel)) return hooks;
            if (service == typeof(ICommandHistoryModel)) return history;
            if (service == typeof(ISettingModel)) return settings;
            throw new InvalidOperationException(service.Name);
        };
        var assembly = typeof(CoreComponent).Assembly;
        var data = Activator.CreateInstance(assembly.GetType("TypeDCore.Commands.Data.CreateComponentCommandData", true), new object[] { MakeProject(), null });
        await (Task)assembly.GetType("TypeDCore.Commands.CreateComponentTypeCommand", true)
            .GetMethod("ExecuteAsync", BindingFlags.Static | BindingFlags.NonPublic).Invoke(null, new object[] { data, null, resources });

        Assert.Equal(vector, Assert.IsType<Vec2>(created[0].CustomProperties[0].DefaultValue));
        Assert.Equal("Stats", propertySettings.Group.Value);
        Assert.Equal(vector, System.Text.Json.JsonSerializer.Deserialize<Vec2>(propertySettings.DefaultValueJson.Value, JSON.CreateOptions()));
        created[0].CustomProperties[0].DefaultValue = new Vec2(9, 9);
        Assert.True(history.Undo());
        Assert.True(history.Redo());
        Assert.Equal(vector, Assert.IsType<Vec2>(created[1].CustomProperties[0].DefaultValue));
        Assert.Equal(CustomPropertyAccess.Private, created[1].CustomProperties[1].Access);
    }
    [Fact]
    public void BaseAutocomplete_FiltersRootAndRequiresAnUnambiguousChoice()
    {
        var root = CoreComponent.EntityComponent();
        var scene = CoreComponent.SceneComponent();
        var entity2d = new Component { Namespace = "Engine", ClassName = "Entity2d", BaseInheritedComponent = root };
        entity2d.Interfaces.Add(typeof(IUpdatable));
        var other = new Component { Namespace = "Game", ClassName = "Entity2d", BaseInheritedComponent = root };
        var sceneBase = new Component { Namespace = "Game", ClassName = "Level", BaseInheritedComponent = scene };
        var type = typeof(CoreComponent).Assembly.GetType("TypeDCore.ViewModel.Dialogs.Project.CreateComponentTypeViewModel", true);
        var viewModel = Activator.CreateInstance(type, new object[]
        {
            null, MakeProject(), null, root, new[] { entity2d, other, sceneBase }, new Dictionary<string, string>()
        });
        object Get(string name) => type.GetProperty(name).GetValue(viewModel);
        void Set(string name, object value) => type.GetProperty(name).SetValue(viewModel, value);
        var suggestions = (IReadOnlyList<string>)Get("BaseTypeSuggestions");
        Assert.Contains(entity2d.FullName, suggestions);
        Assert.Contains(other.FullName, suggestions);
        Assert.DoesNotContain(sceneBase.FullName, suggestions);
        Set("ComponentName", "Player");
        Set("BaseTypeText", "Entity2d");
        type.GetMethod("CommitBaseTypeText").Invoke(viewModel, null);
        Assert.False((bool)type.GetMethod("Validate").Invoke(viewModel, null));
        Assert.Contains("Select an existing base type", (string)Get("ValidationError"));
        Set("BaseTypeText", entity2d.FullName);
        type.GetMethod("CommitBaseTypeText").Invoke(viewModel, null);
        Assert.Same(entity2d, Get("ParentComponent"));
        Assert.Equal("Entity2d", Get("BaseTypeText"));
        type.GetMethod("CommitBaseTypeText").Invoke(viewModel, null);
        Assert.Same(entity2d, Get("ParentComponent"));
        Assert.Equal(true, Get("ComponentUpdatable"));
        Assert.Equal(false, Get("ComponentUpdatableEnabled"));
        Assert.True((bool)type.GetMethod("Validate").Invoke(viewModel, null));

        var roots = ((IEnumerable<Component>)Get("RootTypes")).ToList();
        Set("SelectedRoot", roots[1]);
        suggestions = (IReadOnlyList<string>)Get("BaseTypeSuggestions");
        Assert.Contains(sceneBase.FullName, suggestions);
        Assert.DoesNotContain(entity2d.FullName, suggestions);
        Set("BaseTypeText", "level");
        type.GetMethod("CommitBaseTypeText").Invoke(viewModel, null);
        Assert.Same(sceneBase, Get("ParentComponent"));
        Assert.Equal("Level", Get("BaseTypeText"));
        Set("SelectedRoot", roots[0]);
        Assert.Same(entity2d, Get("ParentComponent"));
        Set("BaseTypeText", "Other");
        Assert.False((bool)type.GetMethod("Validate").Invoke(viewModel, null));
        Set("BaseTypeText", "Entity2d");
        type.GetMethod("CommitBaseTypeText").Invoke(viewModel, null);
        Assert.False((bool)type.GetMethod("Validate").Invoke(viewModel, null));
    }

    [Fact]
    public void RememberedBases_AreRestoredPerRootAndExplicitBaseTakesPrecedence()
    {
        var entity = CoreComponent.EntityComponent();
        var scene = CoreComponent.SceneComponent();
        var entity2d = new Component { Namespace = "Engine", ClassName = "Entity2d", BaseInheritedComponent = entity };
        var level = new Component { Namespace = "Game", ClassName = "Level", BaseInheritedComponent = scene };
        var explicitBase = new Component { Namespace = "Game", ClassName = "Actor", BaseInheritedComponent = entity };
        var moduleTypes = new[] { entity2d, level, explicitBase };
        var remembered = new Dictionary<string, string>
        {
            [entity.FullName] = entity2d.FullName,
            [scene.FullName] = level.FullName
        };
        var type = typeof(CoreComponent).Assembly.GetType("TypeDCore.ViewModel.Dialogs.Project.CreateComponentTypeViewModel", true);
        var viewModel = Activator.CreateInstance(type, new object[] { null, MakeProject(), null, entity, moduleTypes, remembered });
        Assert.Same(entity2d, type.GetProperty("ParentComponent").GetValue(viewModel));
        var roots = ((IEnumerable<Component>)type.GetProperty("RootTypes").GetValue(viewModel)).ToList();
        type.GetProperty("SelectedRoot").SetValue(viewModel, roots[1]);
        Assert.Same(level, type.GetProperty("ParentComponent").GetValue(viewModel));
        var explicitView = Activator.CreateInstance(type, new object[] { null, MakeProject(), null, explicitBase, moduleTypes, remembered });
        Assert.Same(explicitBase, type.GetProperty("ParentComponent").GetValue(explicitView));

        remembered[entity.FullName] = "Unavailable.Entity2d";
        var staleView = Activator.CreateInstance(type, new object[] { null, MakeProject(), null, entity, moduleTypes, remembered });
        Assert.Equal(entity.FullName, ((Component)type.GetProperty("ParentComponent").GetValue(staleView)).FullName);
    }

    [Fact]
    public void RememberedFields_AreOptInAndContextTakesPrecedence()
    {
        var entity = CoreComponent.EntityComponent();
        var scene = CoreComponent.SceneComponent();
        var level = new Component { Namespace = "Game", ClassName = "Level", BaseInheritedComponent = scene };
        var settings = new ComponentCreationSettingContext();
        settings.RootType.Value = scene.FullName;
        settings.LastBaseTypes.Value[scene.FullName] = level.FullName;
        settings.Namespace.Value = "Game.Custom";
        settings.Icon.Value = "custom.png";
        settings.Updatable.Value = false;
        settings.Drawable.Value = false;
        settings.RememberFields.Value = false;
        var type = typeof(CoreComponent).Assembly.GetType("TypeDCore.ViewModel.Dialogs.Project.CreateComponentTypeViewModel", true);
        object Create(string componentNamespace, Component initial) =>
            Activator.CreateInstance(type, new object[] { null, MakeProject(), componentNamespace, initial, new[] { level }, settings });
        object Get(object view, string name) => type.GetProperty(name).GetValue(view);

        var disabled = Create(null, null);
        Assert.Equal(entity.FullName, Get(disabled, "ComponentBaseType"));
        Assert.Equal("Game.Entities", Get(disabled, "ComponentNamespace"));
        Assert.Null(Get(disabled, "IconName"));
        Assert.Equal(true, Get(disabled, "ComponentUpdatable"));

        settings.RememberFields.Value = true;
        var restored = Create(null, null);
        Assert.Equal(scene.FullName, Get(restored, "ComponentBaseType"));
        Assert.Same(level, Get(restored, "ParentComponent"));
        Assert.Equal("Game.Custom", Get(restored, "ComponentNamespace"));
        Assert.Equal("custom.png", Get(restored, "IconName"));
        Assert.Equal(false, Get(restored, "ComponentUpdatable"));
        Assert.Equal(false, Get(restored, "ComponentDrawable"));
        Assert.True(string.IsNullOrEmpty((string)Get(restored, "ComponentName")));
        var explicitBase = new Component { Namespace = "Game", ClassName = "Actor", BaseInheritedComponent = entity };
        var contextual = Create("Game.Actors", explicitBase);
        Assert.Same(explicitBase, Get(contextual, "ParentComponent"));
        Assert.Equal(entity.FullName, Get(contextual, "ComponentBaseType"));
        Assert.Equal("Game.Actors", Get(contextual, "ComponentNamespace"));
    }

    [Fact]
    public async Task RememberedBases_AreSavedOnExitAndReloaded()
    {
        var project = MakeProject();
        typeof(Project).GetProperty(nameof(Project.ProjectName)).SetValue(project, "CreationSettingsTest-" + Guid.NewGuid().ToString("N"));
        var settingsType = typeof(Component).Assembly.GetType("TypeD.Models.SettingModel", true);
        var settings = (ISettingModel)Activator.CreateInstance(settingsType);
        var hooks = (IHookModel)Activator.CreateInstance(typeof(Component).Assembly.GetType("TypeD.Models.HookModel", true));
        var save = new SettingSaveContext();
        Task saveTask = null;
        var saves = DispatchProxy.Create<ISaveModel, CallbackProxy>();
        ((CallbackProxy)saves).Callback = (method, args) =>
        {
            if (method.Name == nameof(ISaveModel.GetSaveContext)) return save;
            if (method.Name == nameof(ISaveModel.SaveNow))
            {
                saveTask = save.SaveAction((Project)args[0]);
                return null;
            }
            throw new InvalidOperationException(method.Name);
        };
        var resources = DispatchProxy.Create<IResourceModel, CallbackProxy>();
        ((CallbackProxy)resources).Callback = (method, args) =>
        {
            var service = method.GetGenericArguments()[0];
            if (service == typeof(ISaveModel)) return saves;
            if (service == typeof(IHookModel)) return hooks;
            if (service == settingsType) return settings;
            throw new InvalidOperationException(service.Name);
        };
        save.Init(resources);
        settings.Init(resources);
        var folder = settings.GetPath(project, SettingLevel.User);
        var file = Path.Combine(folder, settings.GetName<ComponentCreationSettingContext>() + ".json");
        var propertyFile = Path.Combine(folder, settings.GetName<PropertyCreationSettingContext>() + ".json");
        Assert.False(Directory.Exists(folder));
        try
        {
            settings.InitContext<ComponentCreationSettingContext>(project);
            settings.InitContext<PropertyCreationSettingContext>(project);
            var context = settings.GetContext<ComponentCreationSettingContext>(SettingLevel.User);
            context.LastBaseTypes.Value["Entity"] = "Engine.Entity2d";
            context.RememberFields.Value = false;
            context.Namespace.Value = "Game.Entities";
            settings.SetContext(context);
            var propertySettings = settings.GetContext<PropertyCreationSettingContext>(SettingLevel.User);
            propertySettings.RememberFields.Value = false;
            propertySettings.TypeName.Value = typeof(int).FullName;
            propertySettings.DefaultValueJson.Value = "42";
            propertySettings.Group.Value = "Stats";
            settings.SetContext(propertySettings);
            hooks.Shoot(new ExitHook { Project = project });
            Assert.NotNull(saveTask);
            await saveTask;
            Assert.True(File.Exists(file));
            Assert.True(File.Exists(propertyFile));
            settings.InitContext<ComponentCreationSettingContext>(project);
            settings.InitContext<PropertyCreationSettingContext>(project);
            var reloaded = settings.GetContext<ComponentCreationSettingContext>();
            Assert.Equal("Engine.Entity2d", reloaded.LastBaseTypes.Value["Entity"]);
            Assert.False(reloaded.RememberFields.Value);
            Assert.Equal("Game.Entities", reloaded.Namespace.Value);
            var reloadedProperty = settings.GetContext<PropertyCreationSettingContext>();
            Assert.False(reloadedProperty.RememberFields.Value);
            Assert.Equal(typeof(int).FullName, reloadedProperty.TypeName.Value);
            Assert.Equal("42", reloadedProperty.DefaultValueJson.Value);
            Assert.Equal("Stats", reloadedProperty.Group.Value);
        }
        finally
        {
            if (File.Exists(file)) File.Delete(file);
            if (File.Exists(propertyFile)) File.Delete(propertyFile);
            if (Directory.Exists(folder)) Directory.Delete(folder);
        }
    }

    [Fact]
    public void RootSwitching_ResetsParentAndPreservesFieldsAndEntityChoices()
    {
        var type = typeof(CoreComponent).Assembly.GetType("TypeDCore.ViewModel.Dialogs.Project.CreateComponentTypeViewModel", true);
        var project = MakeProject();
        var viewModel = Activator.CreateInstance(type, new object[] { null, project, null, CoreComponent.EntityComponent() });
        object Get(string name) => type.GetProperty(name).GetValue(viewModel);
        void Set(string name, object value) => type.GetProperty(name).SetValue(viewModel, value);
        var roots = ((IEnumerable<Component>)Get("RootTypes")).ToList();
        Assert.Equal(new[] { "Entity", "Scene", "Drawable", "Logic", "EntityData" }, roots.Select(root => root.ClassName));
        Assert.Equal("Game.Entities", Get("ComponentNamespace"));
        Assert.Equal(true, Get("ComponentUpdatable"));
        Assert.Equal(true, Get("ComponentDrawable"));
        Set("ComponentUpdatable", false);
        Set("ComponentDrawable", false);
        Set("ComponentName", "Actor");
        var parent1 = new Component { ClassName = "First", Namespace = "Game", BaseInheritedComponent = roots[0] };
        var parent2 = new Component { ClassName = "Second", Namespace = "Game", BaseInheritedComponent = roots[0] };
        parent1.Interfaces.Add(typeof(IUpdatable));
        parent1.Interfaces.Add(typeof(IDrawable));
        parent2.Interfaces.Add(typeof(IUpdatable));
        parent2.Interfaces.Add(typeof(IDrawable));
        type.GetMethod("OnParentComponentSet").Invoke(viewModel, new object[] { parent1 });
        type.GetMethod("OnParentComponentSet").Invoke(viewModel, new object[] { parent2 });
        Assert.Equal(true, Get("ComponentUpdatable"));
        Assert.Equal(false, Get("ComponentUpdatableEnabled"));
        Set("SelectedRoot", roots[1]);
        Assert.Same(roots[1], Get("ParentComponent"));
        Assert.Equal(roots[1].FullName, Get("ParentComponentFullName"));
        Assert.Equal("Game.Scenes", Get("ComponentNamespace"));
        Assert.Equal("Actor", Get("ComponentName"));
        Assert.Equal(false, Get("ComponentUpdatable"));
        Assert.Equal(false, Get("ComponentDrawable"));
        Assert.Equal(true, Get("ComponentUpdatableEnabled"));
        Set("ComponentNamespace", "Custom.Folder");
        Set("SelectedRoot", roots[2]);
        Set("SelectedRoot", roots[0]);
        Assert.Equal("Custom.Folder", Get("ComponentNamespace"));
        Assert.Equal(true, Get("IsEntity"));
        Assert.Same(parent2, Get("ParentComponent"));
        Assert.Equal("Inherited from Second.", Get("UpdatableDescription"));
        Assert.Equal(true, Get("ComponentUpdatable"));
        type.GetMethod("OnParentComponentSet").Invoke(viewModel, new object[] { roots[0] });
        Assert.Equal(false, Get("ComponentUpdatable"));
        Assert.Equal(false, Get("ComponentDrawable"));

        var contextual = Activator.CreateInstance(type, new object[] { null, project, "Scenes", roots[0] });
        type.GetProperty("SelectedRoot").SetValue(contextual, roots[2]);
        Assert.Equal("Game.Scenes", type.GetProperty("ComponentNamespace").GetValue(contextual));
        var derived = Activator.CreateInstance(type, new object[] { null, project, "Game.Actors", parent1 });
        Assert.Same(parent1, type.GetProperty("ParentComponent").GetValue(derived));
        Assert.Equal(true, type.GetProperty("ComponentUpdatable").GetValue(derived));
        Assert.Equal(roots[0].FullName, type.GetProperty("ComponentBaseType").GetValue(derived));

        var editable = Activator.CreateInstance(type, new object[] { null, project, null, roots[0] });
        var namespaceProperty = type.GetProperty("ComponentNamespace");
        namespaceProperty.SetValue(editable, "Game.Custom");
        namespaceProperty.SetValue(editable, "Game.Entities");
        type.GetProperty("SelectedRoot").SetValue(editable, roots[1]);
        Assert.Equal("Game.Entities", namespaceProperty.GetValue(editable));
    }

    [Fact]
    public void NamespaceFolder_MustBeInsideTheProjectSource()
    {
        var type = typeof(CoreComponent).Assembly.GetType("TypeDCore.ViewModel.Dialogs.Project.CreateComponentTypeBaseViewModel", true);
        var method = type.GetMethod("TryGetNamespace", BindingFlags.Static | BindingFlags.NonPublic);
        var root = Path.Combine(Path.GetTempPath(), "Game");
        var inside = new object[] { root, Path.Combine(root, "Actors", "Enemies"), "Game", null };
        Assert.True((bool)method.Invoke(null, inside));
        Assert.Equal("Game.Actors.Enemies", inside[3]);
        var rootArgs = new object[] { root, root, "Game", null };
        Assert.True((bool)method.Invoke(null, rootArgs));
        Assert.Equal("Game", rootArgs[3]);
        var outside = new object[] { root, root + "-other", "Game", null };
        Assert.False((bool)method.Invoke(null, outside));
        Assert.Null(outside[3]);
    }

    [Fact]
    public void InheritedCapabilities_AreRecognizedAcrossTheWholeBaseChain()
    {
        var root = CoreComponent.EntityComponent();
        var ancestor = new Component { Namespace = "Game", ClassName = "Actor", BaseInheritedComponent = root };
        ancestor.Interfaces.Add(typeof(IUpdatable));
        ancestor.Interfaces.Add(typeof(IDrawable));
        var middle = new Component { Namespace = "Game", ClassName = "Enemy", BaseInheritedComponent = ancestor };
        var child = new Component { Namespace = "Game", ClassName = "Boss", BaseInheritedComponent = middle };
        var type = typeof(CoreComponent).Assembly.GetType("TypeDCore.ViewModel.Dialogs.Project.CreateComponentTypeViewModel", true);
        var viewModel = Activator.CreateInstance(type, new object[] { null, MakeProject(), "Game", middle });
        Assert.Equal(true, type.GetProperty("ComponentUpdatable").GetValue(viewModel));
        Assert.Equal(false, type.GetProperty("ComponentDrawableEnabled").GetValue(viewModel));
        Assert.Equal("Inherited from Enemy.", type.GetProperty("DrawableDescription").GetValue(viewModel));
        var code = new TestEntityCode(child);
        var (source, generated) = code.GenerateForTest();
        Assert.Contains("public override void Update(double dt)", source);
        Assert.Contains("public override void Draw(ICanvas canvas)", source);
        Assert.DoesNotContain("public bool Pause", generated);
        Assert.DoesNotContain("public bool Hidden", generated);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SceneCode_ExposesInheritedDrawHook(bool useExistingSource)
    {
        var root = CoreComponent.SceneComponent();
        var baseScene = new Component { Namespace = "Game", ClassName = "Level", BaseInheritedComponent = root };
        var derivedScene = new Component { Namespace = "Game", ClassName = "BossLevel", BaseInheritedComponent = baseScene };
        var (baseSource, baseGenerated) = new TestSceneCode(baseScene).GenerateForTest();
        var (derivedSource, derivedGenerated) = new TestSceneCode(derivedScene).GenerateForTest();

        Assert.Contains("protected virtual void InternalDraw(ICanvas canvas)", baseSource);
        Assert.Contains("protected override void InternalDraw(ICanvas canvas)", derivedSource);
        Assert.Contains("base.InternalDraw(canvas);", derivedSource);
        var stacks = baseGenerated.IndexOf("DrawAllStacks(Canvas);", StringComparison.Ordinal);
        var hook = baseGenerated.IndexOf("InternalDraw(Canvas);", StringComparison.Ordinal);
        var present = baseGenerated.IndexOf("Canvas?.Present();", StringComparison.Ordinal);
        Assert.True(stacks >= 0 && stacks < hook && hook < present);
        Assert.DoesNotContain("InternalDraw(Canvas);", derivedGenerated);
        Assert.Contains("base.Draw();", derivedGenerated);

        derivedSource = derivedSource
            .Replace("protected override void InternalDraw(ICanvas canvas)", "public int CustomDrawCount { get; private set; }\nprotected override void InternalDraw(ICanvas canvas)")
            .Replace("base.InternalDraw(canvas);", "base.InternalDraw(canvas); CustomDrawCount++;");
        var existingSource = """
            namespace Game
            {
                partial class Level : TypeOEngine.Typedeaf.Core.Scene
                {
                    protected virtual void InternalInitialize() { }
                    protected virtual void InternalUpdate(double dt) { }
                    protected virtual void InternalDraw(TypeOEngine.Typedeaf.Core.Engine.Graphics.Interfaces.ICanvas canvas) { }
                    protected override void Cleanup() { }
                    public override void OnEnter(TypeOEngine.Typedeaf.Core.Scene from) { }
                    public override void OnExit(TypeOEngine.Typedeaf.Core.Scene to) { }
                }
            }
            """;
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES"))
            .Split(Path.PathSeparator)
            .Select(path => MetadataReference.CreateFromFile(path))
            .Append(MetadataReference.CreateFromFile(typeof(TypeOEngine.Typedeaf.Core.Scene).Assembly.Location));
        var compilation = CSharpCompilation.Create("GeneratedSceneCompatibility",
            new[] { useExistingSource ? existingSource : baseSource, baseGenerated, derivedSource, derivedGenerated }
                .Select(source => CSharpSyntaxTree.ParseText(source)),
            references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var assembly = new MemoryStream();
        var result = compilation.Emit(assembly);
        Assert.True(result.Success, string.Join(Environment.NewLine, result.Diagnostics));

        var type = Assembly.Load(assembly.ToArray()).GetType("Game.BossLevel", throwOnError: true);
        var scene = Assert.IsAssignableFrom<TypeOEngine.Typedeaf.Core.Scene>(Activator.CreateInstance(type, nonPublic: true));
        scene.Draw();
        Assert.Equal(1, type.GetProperty("CustomDrawCount").GetValue(scene));
    }

    [Fact]
    public void CreationValidation_ShowsQualifiedNameAndChecksNamespacesAndPendingDuplicates()
    {
        var project = MakeProject();
        var existing = new Component { Namespace = "Game.Actors", ClassName = "Player" };
        project.ComponentTree.AddNode("Player", existing.FullName, existing);
        var type = typeof(CoreComponent).Assembly.GetType("TypeDCore.ViewModel.Dialogs.Project.CreateComponentTypeViewModel", true);
        var viewModel = Activator.CreateInstance(type, new object[] { null, project, "Actors", CoreComponent.EntityComponent() });
        object Get(string name) => type.GetProperty(name).GetValue(viewModel);
        void Set(string name, object value) => type.GetProperty(name).SetValue(viewModel, value);
        Assert.Contains("Game.Actors", (IReadOnlyList<string>)Get("NamespaceSuggestions"));
        Set("ComponentName", "Player");
        Assert.Equal("Game.Actors.Player", Get("ResultName"));
        Assert.Contains("already exists", (string)Get("ValidationError"));
        Set("ComponentName", "My-Actor");
        Assert.Contains("valid C# component name", (string)Get("ValidationError"));
        Set("ComponentName", "@class");
        Assert.Contains("valid C# component name", (string)Get("ValidationError"));
        if (OperatingSystem.IsWindows())
        {
            Set("ComponentName", "CON");
            Assert.Contains("file name", (string)Get("ValidationError"));
        }
        Set("ComponentName", "Actor");
        Set("ComponentNamespace", "Actors.invalid-name");
        Assert.Contains("valid C# namespace", (string)Get("ValidationError"));
        Set("ComponentNamespace", "Gameplay");
        Assert.Equal("Game.Gameplay.Actor", Get("ResultName"));
        Assert.True((bool)type.GetMethod("Validate").Invoke(viewModel, null));
    }

    [Fact]
    public void ExactParentFilter_DoesNotMatchOtherRootNamesContainingTheSelectedName()
    {
        var filter = new FilterHelper { Filters = CoreComponent.EntityComponent().FullName, ExactMatch = true };
        Assert.False(filter.Filter(CoreComponent.EntityComponent().FullName));
        Assert.True(filter.Filter(CoreComponent.EntityComponent().FullName + "Extra"));
        Assert.True(filter.Filter(CoreComponent.EntityComponent().FullName.ToLowerInvariant()));
        Assert.True(filter.Filter(CoreComponent.SceneComponent().FullName));
        Assert.False(new FilterHelper { Filters = "Entity" }.Filter(CoreComponent.EntityComponent().FullName));
    }

    [Fact]
    public Task CreationMenus_UseOneActionAndPreserveBrowserNamespace() =>
        AvaloniaTestSession.Run(CheckCreationMenus);

    private static void CheckCreationMenus()
    {
        var initializerType = typeof(CoreComponent).Assembly.GetType("TypeDCore.TypeDCoreInitializer", true);
        var initializer = Activator.CreateInstance(initializerType, true);
        var registry = DispatchProxy.Create<IEditorCommandRegistry, CallbackProxy>();
        var commands = new List<(string Id, object Data)>();
        ((CallbackProxy)registry).Callback = (method, args) =>
        {
            commands.Add(((string)args[0], args[1]));
            return true;
        };
        initializerType.GetProperty("EditorCommandRegistry", BindingFlags.Instance | BindingFlags.NonPublic)
            .SetValue(initializer, registry);
        var selection = DispatchProxy.Create<INodeSelectionModel, CallbackProxy>();
        ((CallbackProxy)selection).Callback = (method, args) => null;
        initializerType.GetProperty("NodeSelectionModel", BindingFlags.Instance | BindingFlags.NonPublic)
            .SetValue(initializer, selection);
        var componentModel = DispatchProxy.Create<IComponentModel, CallbackProxy>();
        ((CallbackProxy)componentModel).Callback = (method, args) => false;
        initializerType.GetProperty("ComponentModel", BindingFlags.Instance | BindingFlags.NonPublic)
            .SetValue(initializer, componentModel);
        var resources = DispatchProxy.Create<IResourceModel, CallbackProxy>();
        var clipboard = DispatchProxy.Create<INodeClipboardModel, CallbackProxy>();
        ((CallbackProxy)clipboard).Callback = (method, args) => false;
        var hooks = (IHookModel)Activator.CreateInstance(typeof(Component).Assembly.GetType("TypeD.Models.HookModel", true));
        ((CallbackProxy)resources).Callback = (method, args) =>
        {
            var service = method.GetGenericArguments()[0];
            if (service == typeof(INodeClipboardModel)) return clipboard;
            if (service == typeof(INodeSelectionModel)) return selection;
            if (service == typeof(IHookModel)) return hooks;
            throw new InvalidOperationException(service.Name);
        };
        initializerType.GetProperty("Resources").SetValue(initializer, resources);
        var project = (Project)RuntimeHelpers.GetUninitializedObject(typeof(Project));
        using var graphPanel = new GraphPanel(project, resources);
        initializerType.GetProperty("GraphPanel", BindingFlags.Instance | BindingFlags.NonPublic)
            .SetValue(initializer, graphPanel);
        using var timelinePanel = new TimelinePanel();
        initializerType.GetProperty("TimelinePanel", BindingFlags.Instance | BindingFlags.NonPublic)
            .SetValue(initializer, timelinePanel);

        void CheckMenu(MenuItem item, string expectedNamespace)
        {
            Assert.Empty(item.Items);
            item.Click(project);
            var command = commands[^1];
            Assert.Equal("component.create", command.Id);
            Assert.Equal(expectedNamespace, command.Data.GetType().GetProperty("Namespace").GetValue(command.Data));
        }

        var init = new InitUIHook(project);
        initializerType.GetMethod("InitUI", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(initializer, new object[] { init });
        var animationControl = Assert.Single(init.Toolbar.Groups, group => group.Name == "Animation Control");
        Assert.IsType<Avalonia.Controls.StackPanel>(Assert.Single(animationControl.Items).CreateControl());
        var animationTimeline = Assert.Single(init.Toolbar.Groups, group => group.Name == "Animation Timeline");
        Assert.IsType<Avalonia.Controls.StackPanel>(Assert.Single(animationTimeline.Items).CreateControl());
        var projectMenu = Assert.Single(init.Menu.Items, item => item.Name == "_Project");
        CheckMenu(Assert.Single(projectMenu.Items, item => item.Name == "_Create Component"), null);

        var tree = new Tree();
        tree.AddNode("Game", "Game", null);
        var game = tree.Get("Game");
        game.AddNode("Actors", "Actors", null);
        var folder = game.Get("Actors");
        var existing = new Component { ClassName = "Existing", Namespace = "Game.Actors", BaseInheritedComponent = CoreComponent.EntityComponent() };
        folder.AddNode("Existing", "Existing", existing);
        var browser = new ComponentTypeBrowserContextMenuOpenedHook(folder);
        initializerType.GetMethod("ComponentTypeBrowserContextMenuOpened", BindingFlags.Instance | BindingFlags.NonPublic)
            .Invoke(initializer, new object[] { browser });
        CheckMenu(Assert.Single(browser.Menu.Items, item => item.Name == "_Create Component"), "Game.Actors");
        var componentBrowser = new ComponentTypeBrowserContextMenuOpenedHook(folder.Get("Existing"));
        initializerType.GetMethod("ComponentTypeBrowserContextMenuOpened", BindingFlags.Instance | BindingFlags.NonPublic)
            .Invoke(initializer, new object[] { componentBrowser });
        CheckMenu(Assert.Single(componentBrowser.Menu.Items, item => item.Name == "Create _Derived Component"), "Game.Actors");
        Assert.Same(existing, commands[^1].Data.GetType().GetProperty("BaseComponent").GetValue(commands[^1].Data));
        Assert.Single(componentBrowser.Menu.Items, item => item.Name == "_Edit Component...").Click(project);
        Assert.Equal("component.edit-type", commands[^1].Id);
        Assert.Same(existing, commands[^1].Data.GetType().GetProperty("Component").GetValue(commands[^1].Data));

        var data = new Component { ClassName = "Stats", Namespace = "Game.Actors", BaseInheritedComponent = CoreComponent.EntityDataComponent() };
        folder.AddNode("Stats", "Stats", data);
        var dataBrowser = new ComponentTypeBrowserContextMenuOpenedHook(folder.Get("Stats"));
        initializerType.GetMethod("ComponentTypeBrowserContextMenuOpened", BindingFlags.Instance | BindingFlags.NonPublic)
            .Invoke(initializer, new object[] { dataBrowser });
        CheckMenu(Assert.Single(dataBrowser.Menu.Items, item => item.Name == "Create _Derived Component"), "Game.Actors");
        Assert.Same(data, commands[^1].Data.GetType().GetProperty("BaseComponent").GetValue(commands[^1].Data));

        var context = new ComponentContextMenuHook { Project = project, Menu = new Menu() };
        initializerType.GetMethod("ComponentContextMenuOpened", BindingFlags.Instance | BindingFlags.NonPublic)
            .Invoke(initializer, new object[] { context });
        CheckMenu(Assert.Single(context.Menu.Items, item => item.Name == "_Create Component"), null);
    }

    [Fact]
    public void ComponentContextMenu_OffersAddChildOnlyForEligibleTarget()
    {
        var assembly = typeof(CoreComponent).Assembly;
        var initializerType = assembly.GetType("TypeDCore.TypeDCoreInitializer", true);
        var initializer = Activator.CreateInstance(initializerType, true);
        var entity = CoreComponent.EntityComponent();
        var drawable = CoreComponent.DrawableComponent();
        var selection = DispatchProxy.Create<INodeSelectionModel, CallbackProxy>();
        ((CallbackProxy)selection).Callback = (method, args) =>
            method.Name == "get_SelectedNodes" ? new[] { entity } : null;
        initializerType.GetProperty("NodeSelectionModel", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(initializer, selection);
        var componentModel = DispatchProxy.Create<IComponentModel, CallbackProxy>();
        ((CallbackProxy)componentModel).Callback = (_, _) => false;
        initializerType.GetProperty("ComponentModel", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(initializer, componentModel);
        var clipboard = DispatchProxy.Create<INodeClipboardModel, CallbackProxy>();
        ((CallbackProxy)clipboard).Callback = (_, _) => false;
        var resources = DispatchProxy.Create<IResourceModel, CallbackProxy>();
        ((CallbackProxy)resources).Callback = (_, _) => clipboard;
        initializerType.GetProperty("Resources").SetValue(initializer, resources);
        var addPropertyType = assembly.GetType("TypeDCore.Commands.AddCustomPropertyCommand", true);
        initializerType.GetProperty("AddCustomPropertyCommand", BindingFlags.Instance | BindingFlags.NonPublic)
            .SetValue(initializer, RuntimeHelpers.GetUninitializedObject(addPropertyType));
        var templateCommandType = assembly.GetType("TypeDCore.Commands.SetEntityDataTemplateCommand", true);
        initializerType.GetProperty("SetEntityDataTemplateCommand", BindingFlags.Instance | BindingFlags.NonPublic)
            .SetValue(initializer, RuntimeHelpers.GetUninitializedObject(templateCommandType));
        object executedData = null;
        var registry = DispatchProxy.Create<IEditorCommandRegistry, CallbackProxy>();
        ((CallbackProxy)registry).Callback = (_, args) => { executedData = args[1]; return true; };
        initializerType.GetProperty("EditorCommandRegistry", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(initializer, registry);
        var project = MakeProject();

        Menu CreateMenu(Component target)
        {
            var hook = new ComponentContextMenuHook { Project = project, OpenedComponent = entity, SelectedComponent = target, Menu = new Menu() };
            initializerType.GetMethod("ComponentContextMenuOpened", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(initializer, new object[] { hook });
            return hook.Menu;
        }

        Assert.DoesNotContain(CreateMenu(drawable).Items, item => item.Name == "_Add Child Node");
        var data = CoreComponent.EntityDataComponent();
        typeof(Component).GetProperty(nameof(Component.ParentComponent)).SetValue(data, entity);
        Assert.Contains(CreateMenu(data).Items, item => item.Name == "Set EntityData _Template...");
        Assert.DoesNotContain(CreateMenu(drawable).Items, item => item.Name == "Set EntityData _Template...");
        var add = Assert.Single(CreateMenu(entity).Items, item => item.Name == "_Add Child Node");
        add.Click(project);
        Assert.Same(entity, executedData.GetType().GetProperty("Node").GetValue(executedData));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OpenComponentCommand_ExcludesAbstractTypesFromPicker(bool selectComponent)
    {
        var project = MakeProject();
        var component = CoreComponent.EntityComponent();
        object[] dialogArguments = null;
        Component opened = null;
        var dialog = DispatchProxy.Create<IEditorDialogModel, CallbackProxy>();
        ((CallbackProxy)dialog).Callback = (_, args) =>
        {
            dialogArguments = args;
            return Task.FromResult(selectComponent ? component : null);
        };
        var components = DispatchProxy.Create<IComponentModel, CallbackProxy>();
        ((CallbackProxy)components).Callback = (_, args) => { opened = (Component)args[1]; return null; };
        var panels = DispatchProxy.Create<IPanelModel, CallbackProxy>();
        ((CallbackProxy)panels).Callback = (method, _) =>
            method.Name == nameof(IPanelModel.GetPanels) ? new List<Panel>() : null;
        var registry = DispatchProxy.Create<IEditorCommandRegistry, CallbackProxy>();
        ((CallbackProxy)registry).Callback = (_, _) => null;
        var resources = DispatchProxy.Create<IResourceModel, CallbackProxy>();
        ((CallbackProxy)resources).Callback = (method, _) =>
        {
            var service = method.GetGenericArguments()[0];
            if (service == typeof(IEditorDialogModel)) return dialog;
            if (service == typeof(IComponentModel)) return components;
            if (service == typeof(IPanelModel)) return panels;
            if (service == typeof(IEditorCommandRegistry)) return registry;
            throw new InvalidOperationException(service.Name);
        };
        var resourceProperty = typeof(ViewModelBase).GetProperty(nameof(ViewModelBase.ResourceModel));
        var previousResources = resourceProperty.GetValue(null);
        resourceProperty.SetValue(null, resources);
        try
        {
            var commandType = typeof(CoreComponent).Assembly.GetType("TypeDCore.Commands.OpenComponentCommand", true);
            var command = (CustomCommand)Activator.CreateInstance(commandType, new object[] { project, resources });
            command.Execute(new OpenComponentCommandData { Project = project });

            Assert.NotNull(dialogArguments);
            Assert.Same(project, dialogArguments[0]);
            Assert.Equal(true, dialogArguments[3]);
            Assert.Same(selectComponent ? component : null, opened);
        }
        finally
        {
            resourceProperty.SetValue(null, previousResources);
        }
    }

    [Fact]
    public void AddChildCommand_UsesExplicitTargetInsteadOfUnrelatedSelection()
    {
        var entity = CoreComponent.EntityComponent();
        var drawable = CoreComponent.DrawableComponent();
        var selection = DispatchProxy.Create<INodeSelectionModel, CallbackProxy>();
        ((CallbackProxy)selection).Callback = (method, _) => method.Name switch
        {
            "get_SelectedNodes" => new[] { entity },
            "get_SelectedNode" => entity,
            _ => null
        };
        var dialogCalls = 0;
        var dialog = DispatchProxy.Create<IEditorDialogModel, CallbackProxy>();
        ((CallbackProxy)dialog).Callback = (_, _) => { dialogCalls++; return Task.FromResult<Component>(null); };
        var registry = DispatchProxy.Create<IEditorCommandRegistry, CallbackProxy>();
        ((CallbackProxy)registry).Callback = (_, _) => null;
        var resources = DispatchProxy.Create<IResourceModel, CallbackProxy>();
        ((CallbackProxy)resources).Callback = (method, _) =>
        {
            var service = method.GetGenericArguments()[0];
            if (service == typeof(INodeSelectionModel)) return selection;
            if (service == typeof(IEditorDialogModel)) return dialog;
            if (service == typeof(IEditorCommandRegistry)) return registry;
            return null;
        };
        var resourceProperty = typeof(ViewModelBase).GetProperty(nameof(ViewModelBase.ResourceModel));
        var previousResources = resourceProperty.GetValue(null);
        resourceProperty.SetValue(null, resources);
        try
        {
            var assembly = typeof(CoreComponent).Assembly;
            var commandType = assembly.GetType("TypeDCore.Commands.AddNodeCommand", true);
            var command = (CustomCommand)Activator.CreateInstance(commandType, new object[] { resources });
            var dataType = typeof(AddNodeCommandData);
            var data = Activator.CreateInstance(dataType);
            dataType.GetProperty("Project").SetValue(data, MakeProject());
            dataType.GetProperty("Node").SetValue(data, drawable);

            Assert.False(command.CanExecute(data));
            command.Execute(data);
            Assert.Equal(0, dialogCalls);

            dataType.GetProperty("Node").SetValue(data, entity);
            Assert.True(command.CanExecute(data));
            command.Execute(data);
            Assert.Equal(1, dialogCalls);
        }
        finally
        {
            resourceProperty.SetValue(null, previousResources);
        }
    }

    [Theory]
    [InlineData("Entity", true, true)]
    [InlineData("Scene", false, true)]
    [InlineData("DrawStack", false, true)]
    [InlineData("Game", false, false)]
    public void AddChildCommand_FiltersEntityDataByParentType(string parentType, bool acceptsData, bool acceptsEntity)
    {
        var parent = parentType switch
        {
            "Entity" => CoreComponent.EntityComponent(),
            "Scene" => CoreComponent.SceneComponent(),
            "DrawStack" => CoreComponent.DrawStackComponent(),
            "Game" => CoreComponent.GameComponent(),
            _ => throw new ArgumentOutOfRangeException(nameof(parentType))
        };
        var selection = DispatchProxy.Create<INodeSelectionModel, CallbackProxy>();
        ((CallbackProxy)selection).Callback = (method, _) => method.Name switch
        {
            "get_SelectedNodes" => new[] { parent },
            "get_SelectedNode" => parent,
            _ => null
        };
        FilterHelper typeFilter = null;
        var dialog = DispatchProxy.Create<IEditorDialogModel, CallbackProxy>();
        ((CallbackProxy)dialog).Callback = (_, args) =>
        {
            typeFilter = (FilterHelper)args[1];
            return Task.FromResult<Component>(null);
        };
        var registry = DispatchProxy.Create<IEditorCommandRegistry, CallbackProxy>();
        ((CallbackProxy)registry).Callback = (_, _) => null;
        var resources = DispatchProxy.Create<IResourceModel, CallbackProxy>();
        ((CallbackProxy)resources).Callback = (method, _) =>
        {
            var service = method.GetGenericArguments()[0];
            if (service == typeof(INodeSelectionModel)) return selection;
            if (service == typeof(IEditorDialogModel)) return dialog;
            if (service == typeof(IEditorCommandRegistry)) return registry;
            return null;
        };
        var resourceProperty = typeof(ViewModelBase).GetProperty(nameof(ViewModelBase.ResourceModel));
        var previousResources = resourceProperty.GetValue(null);
        resourceProperty.SetValue(null, resources);
        try
        {
            var assembly = typeof(CoreComponent).Assembly;
            var commandType = assembly.GetType("TypeDCore.Commands.AddNodeCommand", true);
            var command = (CustomCommand)Activator.CreateInstance(commandType, new object[] { resources });
            var dataType = typeof(AddNodeCommandData);
            var data = Activator.CreateInstance(dataType);
            dataType.GetProperty("Project").SetValue(data, MakeProject());
            dataType.GetProperty("Node").SetValue(data, parent);
            command.Execute(data);

            Assert.NotNull(typeFilter);
            var dataComponent = new Component
            {
                Namespace = "Game",
                ClassName = "CustomData",
                BaseInheritedComponent = CoreComponent.EntityDataComponent()
            };
            Assert.Equal(!acceptsData, typeFilter.Filter(dataComponent.RootBaseComponent.FullName));
            Assert.Equal(!acceptsEntity, typeFilter.Filter(CoreComponent.EntityComponent().RootBaseComponent.FullName));
            if (parentType == "Game")
                Assert.False(typeFilter.Filter(CoreComponent.SceneComponent().RootBaseComponent.FullName));
            if (parentType == "Scene")
                Assert.False(typeFilter.Filter(CoreComponent.DrawStackComponent().RootBaseComponent.FullName));
            ((AddNodeCommandData)data).Definition = dataComponent;
            Assert.Equal(acceptsData, command.CanExecute(data));
            ((AddNodeCommandData)data).Definition = new Component
            {
                Namespace = "Game", ClassName = "CustomEntity", BaseInheritedComponent = CoreComponent.EntityComponent()
            };
            Assert.Equal(acceptsEntity, command.CanExecute(data));
            parent.ReadOnly = true;
            Assert.False(command.CanExecute(data));
            parent.ReadOnly = false;
            parent.Removed = true;
            Assert.False(command.CanExecute(data));
            parent.Removed = false;
            ((AddNodeCommandData)data).Definition = parent;
            Assert.False(command.CanExecute(data));
        }
        finally
        {
            resourceProperty.SetValue(null, previousResources);
        }
    }

    [Theory]
    [InlineData("EntityData", "CreateEntityData", true, false, true)]
    [InlineData("Entity", "CreateEntity", true, false, true)]
    [InlineData("Scene", "CreateScene", false, false, true)]
    [InlineData("Drawable", "CreateDrawable", true, false, true)]
    [InlineData("Logic", "CreateLogic", true, false, true)]
    [InlineData("Logic", "CreateLogic", true, true, true)]
    [InlineData("Entity", "CreateEntity", true, false, false)]
    [InlineData("Entity", "CreateEntity", true, true, true)]
    [InlineData("Drawable", "CreateDrawable", true, true, true)]
    public async Task Creation_DispatchesSelectedRootAndReplaysHistory(string selected, string method, bool firesHook, bool handled, bool remember)
    {
        var initial = CoreComponent.EntityComponent();
        var root = selected == "Scene" ? CoreComponent.SceneComponent()
            : selected == "Drawable" ? CoreComponent.DrawableComponent()
            : selected == "Logic" ? CoreComponent.LogicComponent()
            : selected == "EntityData" ? CoreComponent.EntityDataComponent() : initial;
        var options = new ComponentCreationOptions
        {
            Name = "Example", Namespace = "Custom", ParentComponent = root, BaseType = root.FullName,
            Icon = "icon.png", Updatable = true, Drawable = true, RememberFields = remember
        };
        var calls = new List<string>();
        var dialog = DispatchProxy.Create<IEditorDialogModel, CallbackProxy>();
        ((CallbackProxy)dialog).Callback = (m, args) =>
        {
            Assert.Equal(initial.FullName, ((Component)args[2]).FullName);
            return Task.FromResult(options);
        };
        var model = DispatchProxy.Create<ITypeDCoreProjectModel, CallbackProxy>();
        ((CallbackProxy)model).Callback = (m, args) =>
        {
            calls.Add(m.Name);
            Assert.Equal("Example", args[1]);
            Assert.Equal("Custom", args[2]);
            Assert.Same(root, args[3]);
            Assert.Equal("icon.png", args[^2]);
            Assert.Empty((List<CustomProperty>)args[^1]);
            if (m.Name == "CreateEntity")
            {
                Assert.Equal(true, args[4]);
                Assert.Equal(true, args[5]);
            }
            return new Component { ClassName = "Example", Namespace = "Custom" };
        };
        var provider = DispatchProxy.Create<IComponentProvider, CallbackProxy>();
        ((CallbackProxy)provider).Callback = (m, args) => { calls.Add(m.Name); return null; };
        var historyType = typeof(Component).Assembly.GetType("TypeD.Models.CommandHistoryModel", true);
        var history = (ICommandHistoryModel)Activator.CreateInstance(historyType);
        var hookType = typeof(Component).Assembly.GetType("TypeD.Models.HookModel", true);
        var hooks = (IHookModel)Activator.CreateInstance(hookType);
        var hookCount = 0;
        hooks.AddHook<CreateComponentHook>(hook => { hookCount++; hook.Handled = handled; });
        var creationSettings = new ComponentCreationSettingContext();
        creationSettings.Updatable.Value = false;
        creationSettings.Drawable.Value = false;
        var savedSettings = 0;
        var settings = DispatchProxy.Create<ISettingModel, CallbackProxy>();
        ((CallbackProxy)settings).Callback = (m, args) =>
        {
            if (m.Name == nameof(ISettingModel.GetContext)) return creationSettings;
            if (m.Name == nameof(ISettingModel.SetContext)) { savedSettings++; return null; }
            throw new InvalidOperationException(m.Name);
        };
        var resources = DispatchProxy.Create<IResourceModel, CallbackProxy>();
        ((CallbackProxy)resources).Callback = (m, args) =>
        {
            var service = m.GetGenericArguments()[0];
            if (service == typeof(IEditorDialogModel)) return dialog;
            if (service == typeof(ITypeDCoreProjectModel)) return model;
            if (service == typeof(IComponentProvider)) return provider;
            if (service == typeof(ICommandHistoryModel)) return history;
            if (service == typeof(IHookModel)) return hooks;
            if (service == typeof(ISettingModel)) return settings;
            throw new InvalidOperationException(service.Name);
        };
        var project = (Project)RuntimeHelpers.GetUninitializedObject(typeof(Project));
        var assembly = typeof(CoreComponent).Assembly;
        var dataType = assembly.GetType("TypeDCore.Commands.Data.CreateComponentCommandData", true);
        var data = Activator.CreateInstance(dataType, new object[] { project, null });
        var commandType = assembly.GetType("TypeDCore.Commands.CreateComponentTypeCommand", true);
        var execute = commandType.GetMethod("ExecuteAsync", BindingFlags.Static | BindingFlags.NonPublic);
        await (Task)execute.Invoke(null, new object[] { data, initial, resources });

        Assert.Equal(firesHook ? 1 : 0, hookCount);
        if (handled)
        {
            Assert.Empty(calls);
            Assert.False(history.CanUndo);
            Assert.Equal(0, savedSettings);
            return;
        }
        Assert.Equal(new[] { method }, calls);
        Assert.Equal(remember, creationSettings.RememberFields.Value);
        if (remember)
        {
            Assert.Equal(root.FullName, creationSettings.LastBaseTypes.Value[root.FullName]);
            Assert.Equal(root.FullName, creationSettings.RootType.Value);
            Assert.Equal("Custom", creationSettings.Namespace.Value);
            Assert.Equal("icon.png", creationSettings.Icon.Value);
            Assert.Equal(selected == "Entity", creationSettings.Updatable.Value);
            Assert.Equal(selected == "Entity", creationSettings.Drawable.Value);
        }
        else
            Assert.Empty(creationSettings.LastBaseTypes.Value);
        Assert.Equal(1, savedSettings);
        Assert.True(history.Undo());
        Assert.True(history.Redo());
        Assert.Equal(new[] { method, "Delete", method }, calls);
        Assert.Equal(firesHook ? 1 : 0, hookCount);
    }

    [Fact]
    public void LogicProjectModel_ForwardsCreationDataToComponentProvider()
    {
        var project = MakeProject();
        var root = CoreComponent.LogicComponent();
        var parent = new Component { ClassName = "BaseLogic", Namespace = "Game", BaseInheritedComponent = root };
        var properties = new List<CustomProperty> { new() { Name = "Speed", TypeName = typeof(int).FullName, DefaultValue = 5 } };
        var created = new Component { ClassName = "Movement", Namespace = "Game.Logics", BaseInheritedComponent = parent };
        var template = new LogicComponentTemplate();
        typeof(TypeD.Components.ComponentTemplate).GetProperty(nameof(TypeD.Components.ComponentTemplate.Component))
            .SetValue(template, created);
        var provider = DispatchProxy.Create<IComponentProvider, CallbackProxy>();
        ((CallbackProxy)provider).Callback = (method, args) =>
        {
            Assert.Equal(nameof(IComponentProvider.Create), method.Name);
            Assert.Same(project, args[0]);
            Assert.Equal("Movement", args[1]);
            Assert.Equal("Game.Logics", args[2]);
            Assert.Same(parent, args[3]);
            Assert.Null(args[4]);
            Assert.Equal("logic.png", args[5]);
            Assert.Same(properties, args[6]);
            return template;
        };
        var projects = DispatchProxy.Create<IProjectModel, CallbackProxy>();
        ((CallbackProxy)projects).Callback = (method, args) =>
        {
            Assert.Equal(nameof(IProjectModel.TransformNamespaceString), method.Name);
            Assert.Equal("Logics", args[1]);
            return "Game.Logics";
        };
        var resources = DispatchProxy.Create<IResourceModel, CallbackProxy>();
        ((CallbackProxy)resources).Callback = (method, args) =>
        {
            var service = method.GetGenericArguments()[0];
            if (service == typeof(IComponentProvider)) return provider;
            if (service == typeof(IProjectModel)) return projects;
            return null;
        };
        var modelType = typeof(CoreComponent).Assembly.GetType("TypeDCore.Models.TypeDCoreProjectModel", true);
        var model = (ITypeDCoreProjectModel)Activator.CreateInstance(modelType);
        model.Init(resources);

        Assert.Same(created, model.CreateLogic(project, "Movement", "Logics", parent, "logic.png", properties));
    }

    [Fact]
    public async Task CancelledComponentCreation_DoesNotUpdatePreferences()
    {
        var dialog = DispatchProxy.Create<IEditorDialogModel, CallbackProxy>();
        ((CallbackProxy)dialog).Callback = (method, args) => Task.FromResult<ComponentCreationOptions>(null);
        var resources = DispatchProxy.Create<IResourceModel, CallbackProxy>();
        ((CallbackProxy)resources).Callback = (method, args) =>
        {
            if (method.GetGenericArguments()[0] == typeof(IEditorDialogModel)) return dialog;
            throw new InvalidOperationException("Cancellation should not access other services.");
        };
        var assembly = typeof(CoreComponent).Assembly;
        var dataType = assembly.GetType("TypeDCore.Commands.Data.CreateComponentCommandData", true);
        var data = Activator.CreateInstance(dataType, new object[] { MakeProject(), null });
        var command = assembly.GetType("TypeDCore.Commands.CreateComponentTypeCommand", true);
        await (Task)command.GetMethod("ExecuteAsync", BindingFlags.Static | BindingFlags.NonPublic)
            .Invoke(null, new object[] { data, null, resources });
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(1)]
    public async Task AddProperty_OnlyUpdatesPreferencesAfterSuccessfulCreation(int choice)
    {
        var property = new CustomProperty
        {
            Name = "Health", TypeName = typeof(int).FullName, DefaultValue = 42,
            Description = "Hit points", Group = "Stats", Access = CustomPropertyAccess.Public
        };
        (CustomProperty Property, Type Type, bool RememberFields)? result = choice < 0
            ? null : (property, typeof(int), choice == 1);
        var creationSettings = new PropertyCreationSettingContext();
        creationSettings.RememberFields.Value = true;
        creationSettings.Group.Value = "Previous";
        var savedSettings = 0;
        var settings = DispatchProxy.Create<ISettingModel, CallbackProxy>();
        ((CallbackProxy)settings).Callback = (method, args) =>
        {
            if (method.Name == nameof(ISettingModel.GetContext)) return creationSettings;
            if (method.Name == nameof(ISettingModel.SetContext)) { savedSettings++; return null; }
            throw new InvalidOperationException(method.Name);
        };
        var dialog = DispatchProxy.Create<IEditorDialogModel, CallbackProxy>();
        ((CallbackProxy)dialog).Callback = (method, args) => Task.FromResult(result);
        var properties = DispatchProxy.Create<IPropertyModel, CallbackProxy>();
        ((CallbackProxy)properties).Callback = (method, args) => Array.Empty<IPropertyDefinition>();
        var provider = DispatchProxy.Create<IComponentProvider, CallbackProxy>();
        ((CallbackProxy)provider).Callback = (method, args) => null;
        var projects = DispatchProxy.Create<IProjectModel, CallbackProxy>();
        ((CallbackProxy)projects).Callback = (method, args) => null;
        var registry = DispatchProxy.Create<IEditorCommandRegistry, CallbackProxy>();
        ((CallbackProxy)registry).Callback = (method, args) => null;
        var selection = DispatchProxy.Create<INodeSelectionModel, CallbackProxy>();
        var log = DispatchProxy.Create<ILogModel, CallbackProxy>();
        var hooks = (IHookModel)Activator.CreateInstance(typeof(Component).Assembly.GetType("TypeD.Models.HookModel", true));
        var history = (ICommandHistoryModel)Activator.CreateInstance(typeof(Component).Assembly.GetType("TypeD.Models.CommandHistoryModel", true));
        var resources = DispatchProxy.Create<IResourceModel, CallbackProxy>();
        ((CallbackProxy)resources).Callback = (method, args) =>
        {
            var service = method.GetGenericArguments()[0];
            if (service == typeof(ISettingModel)) return settings;
            if (service == typeof(IEditorDialogModel)) return dialog;
            if (service == typeof(IPropertyModel)) return properties;
            if (service == typeof(IComponentProvider)) return provider;
            if (service == typeof(IProjectModel)) return projects;
            if (service == typeof(IEditorCommandRegistry)) return registry;
            if (service == typeof(INodeSelectionModel)) return selection;
            if (service == typeof(ILogModel)) return log;
            if (service == typeof(IHookModel)) return hooks;
            if (service == typeof(ICommandHistoryModel)) return history;
            throw new InvalidOperationException(service.Name);
        };
        var assembly = typeof(CoreComponent).Assembly;
        var resourceProperty = typeof(ViewModelBase).GetProperty(nameof(ViewModelBase.ResourceModel));
        var previousResources = resourceProperty.GetValue(null);
        resourceProperty.SetValue(null, resources);
        try
        {
            var commandType = assembly.GetType("TypeDCore.Commands.AddCustomPropertyCommand", true);
            var command = Activator.CreateInstance(commandType, new object[] { resources });
            var dataType = assembly.GetType("TypeDCore.Commands.Data.ComponentCommandData", true);
            var data = Activator.CreateInstance(dataType);
            var component = CoreComponent.EntityComponent();
            dataType.GetProperty("Project").SetValue(data, MakeProject());
            dataType.GetProperty("Component").SetValue(data, component);
            await (Task)commandType.GetMethod("ExecuteAsync", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(command, new[] { data });

            if (choice < 0)
            {
                Assert.Empty(component.CustomProperties);
                Assert.Equal(0, savedSettings);
                Assert.True(creationSettings.RememberFields.Value);
                Assert.Equal("Previous", creationSettings.Group.Value);
            }
            else
            {
                Assert.Single(component.CustomProperties);
                Assert.Equal(1, savedSettings);
                Assert.Equal(choice == 1, creationSettings.RememberFields.Value);
                Assert.Equal(choice == 1 ? "Stats" : "Previous", creationSettings.Group.Value);
                if (choice == 1)
                {
                    Assert.Equal(typeof(int).FullName, creationSettings.TypeName.Value);
                    Assert.Equal("42", creationSettings.DefaultValueJson.Value);
                    Assert.Equal("Hit points", creationSettings.Description.Value);
                }
            }
        }
        finally
        {
            resourceProperty.SetValue(null, previousResources);
        }
    }

    [Fact]
    public void RestoreNode_RespectsInstanceLimitForMultiSelectionAndHistory()
    {
        var parent = CoreComponent.GameComponent();
        typeof(TypeD.Components.ComponentTemplate).GetProperty("Component").SetValue(parent.Template, parent);
        var first = new Component { ClassName = "Limited", Namespace = "Test", Template = new LimitedTemplate(), Removed = true };
        var second = new Component { ClassName = "Limited", Namespace = "Test", Template = new LimitedTemplate(), Removed = true };
        foreach (var child in new[] { first, second })
        {
            typeof(Component).GetProperty(nameof(Component.ParentComponent)).SetValue(child, parent);
            parent.Children.Add(child);
        }

        var selection = DispatchProxy.Create<INodeSelectionModel, CallbackProxy>();
        ((CallbackProxy)selection).Callback = (method, _) =>
            method.Name == "get_SelectedNodes" ? new[] { first, second } : null;
        var model = DispatchProxy.Create<IComponentModel, CallbackProxy>();
        ((CallbackProxy)model).Callback = (method, args) =>
        {
            if (method.Name != nameof(IComponentModel.SetRemoved))
                throw new InvalidOperationException(method.Name);
            ((Component)args[1]).Removed = (bool)args[2];
            return null;
        };
        var registry = DispatchProxy.Create<IEditorCommandRegistry, CallbackProxy>();
        ((CallbackProxy)registry).Callback = (_, _) => null;
        var history = (ICommandHistoryModel)Activator.CreateInstance(typeof(Component).Assembly.GetType("TypeD.Models.CommandHistoryModel", true));
        var resources = DispatchProxy.Create<IResourceModel, CallbackProxy>();
        ((CallbackProxy)resources).Callback = (method, _) => method.GetGenericArguments()[0] switch
        {
            var service when service == typeof(INodeSelectionModel) => selection,
            var service when service == typeof(IComponentModel) => model,
            var service when service == typeof(IEditorCommandRegistry) => registry,
            var service when service == typeof(ICommandHistoryModel) => history,
            var service => throw new InvalidOperationException(service.Name)
        };
        var commandType = typeof(CoreComponent).Assembly.GetType("TypeDCore.Commands.RestoreNodeCommand", true);
        var command = Activator.CreateInstance(commandType, new object[] { resources });
        var dataType = typeof(CoreComponent).Assembly.GetType("TypeDCore.Commands.Data.RemoveNodeCommandData", true);
        var data = Activator.CreateInstance(dataType);
        dataType.GetProperty("Project").SetValue(data, MakeProject());

        var canExecute = commandType.GetMethod("CanExecute", new[] { dataType });
        var execute = commandType.GetMethod("Execute", new[] { dataType });
        Assert.True((bool)canExecute.Invoke(command, new[] { data }));
        execute.Invoke(command, new[] { data });
        Assert.False(first.Removed);
        Assert.True(second.Removed);
        Assert.False((bool)canExecute.Invoke(command, new[] { data }));
        Assert.True(history.Undo());
        Assert.True(first.Removed);
        Assert.True(history.Redo());
        Assert.False(first.Removed);
        Assert.True(second.Removed);
    }

    private sealed class LimitedTemplate : TypeD.Components.ComponentTemplate<TypeDCore.Code.Game.GameCode>
    {
        public override int MaxInstancesPerParent => 1;
        public override void ChildrenFilter(FilterHelper filter) { }
    }

    public class CallbackProxy : DispatchProxy
    {
        public Func<MethodInfo, object[], object> Callback { get; set; }
        protected override object Invoke(MethodInfo targetMethod, object[] args) => Callback(targetMethod, args);
    }

    private sealed class TestEntityCode(Component component) : EntityCode(component)
    {
        public (string Source, string Generated) GenerateForTest()
        {
            Writer.TargetFile = TypeDFile;
            InitTypeDClass();
            Writer.TargetFile = BaseFile;
            InitClass();
            Generate();
            return (BaseFile.Output.ToString(), TypeDFile.Output.ToString());
        }
    }

    private sealed class TestSceneCode(Component component) : TypeDCore.Code.Scene.SceneCode(component)
    {
        public (string Source, string Generated) GenerateForTest()
        {
            Writer.TargetFile = TypeDFile;
            InitTypeDClass();
            Writer.TargetFile = BaseFile;
            InitClass();
            Generate();
            return (BaseFile.Output.ToString(), TypeDFile.Output.ToString());
        }
    }

    private sealed class TestLogicCode(Component component) : TypeDCore.Code.Logic.LogicCode(component)
    {
        public (string Source, string Generated) GenerateForTest()
        {
            Writer.TargetFile = BaseFile;
            InitClass();
            Writer.TargetFile = TypeDFile;
            InitTypeDClass();
            Generate();
            return (BaseFile.Output.ToString(), TypeDFile.Output.ToString());
        }
    }

    [Fact]
    public void EntityDataRoot_IsSelectableAndSupportsDerivedBaseTypes()
    {
        var root = CoreComponent.EntityDataComponent();
        var parent = new Component { Namespace = "Game.Data", ClassName = "Stats", BaseInheritedComponent = root, Template = root.Template };
        var type = typeof(CoreComponent).Assembly.GetType("TypeDCore.ViewModel.Dialogs.Project.CreateComponentTypeViewModel", true);
        var view = Activator.CreateInstance(type, new object[] { null, MakeProject(), null, parent, new[] { parent }, new Dictionary<string, string>() });

        Assert.Equal(typeof(TypeOEngine.Typedeaf.Core.Entities.EntityData).FullName, root.FullName);
        Assert.False(root.Template.CanHaveChildren);
        var filter = new FilterHelper();
        root.Template.ChildrenFilter(filter);
        Assert.True(filter.ExcludeAll);
        Assert.Same(parent, type.GetProperty("ParentComponent").GetValue(view));
        Assert.Equal(root.FullName, type.GetProperty("ComponentBaseType").GetValue(view));
        Assert.Equal("Game.EntityData", type.GetProperty("ComponentNamespace").GetValue(view));
        Assert.False((bool)type.GetProperty("IsEntity").GetValue(view));
        Assert.Contains(parent.FullName, (IReadOnlyList<string>)type.GetProperty("BaseTypeSuggestions").GetValue(view));
        type.GetProperty("ComponentName").SetValue(view, "PlayerStats");
        Assert.True((bool)type.GetMethod("Validate").Invoke(view, null));
    }

    [Fact]
    public void EntityDataCode_CompilesAndRunsInheritedLifecycle()
    {
        var root = CoreComponent.EntityDataComponent();
        var parent = new Component { Namespace = "Game", ClassName = "Stats", BaseInheritedComponent = root };
        parent.CustomProperties.Add(new CustomProperty { Name = "Health", TypeName = typeof(int).FullName, DefaultValue = 42 });
        var child = new Component { Namespace = "Game", ClassName = "PlayerStats", BaseInheritedComponent = parent };
        var (baseSource, baseGenerated) = new TestEntityDataCode(parent).GenerateForTest();
        var (derivedSource, derivedGenerated) = new TestEntityDataCode(child).GenerateForTest();
        derivedSource = derivedSource
            .Replace("protected override void InternalInitialize()", "public int InitCount { get; private set; }\nprotected override void InternalInitialize()")
            .Replace("base.InternalInitialize();", "base.InternalInitialize(); InitCount++;");

        var ownerSource = """
            namespace Game
            {
                class Owner : TypeOEngine.Typedeaf.Core.Engine.TypeOObject
                {
                    [TypeOEngine.Typedeaf.Core.Attributes.TypeOInject]
                    public PlayerStats Data { get; set; }
                    protected override void Initialize() { }
                    protected override void Cleanup() { }
                }
            }
            """;
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES"))
            .Split(Path.PathSeparator)
            .Select(path => MetadataReference.CreateFromFile(path))
            .Append(MetadataReference.CreateFromFile(typeof(TypeOEngine.Typedeaf.Core.Entities.EntityData).Assembly.Location));
        var compilation = CSharpCompilation.Create("GeneratedEntityData",
            new[] { baseSource, baseGenerated, derivedSource, derivedGenerated, ownerSource }.Select(source => CSharpSyntaxTree.ParseText(source)),
            references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var assembly = new MemoryStream();
        var result = compilation.Emit(assembly);
        Assert.True(result.Success, string.Join(Environment.NewLine, result.Diagnostics));

        var generatedAssembly = Assembly.Load(assembly.ToArray());
        var type = generatedAssembly.GetType("Game.PlayerStats", throwOnError: true);
        Assert.NotNull(type.GetConstructor(Type.EmptyTypes));
        var ownerType = generatedAssembly.GetType("Game.Owner", throwOnError: true);
        var owner = (TypeOEngine.Typedeaf.Core.Engine.TypeOObject)Activator.CreateInstance(ownerType);
        var engine = (TypeOEngine.Typedeaf.Core.Engine.TypeO)TypeOEngine.Typedeaf.Core.Engine.TypeO.Create<TypeOTest.TestGame>("EntityData test");
        engine.Start();
        engine.Context.InitializeObject(owner);
        var instance = Assert.IsAssignableFrom<TypeOEngine.Typedeaf.Core.Entities.EntityData>(ownerType.GetProperty("Data").GetValue(owner));
        Assert.True(instance.Initialized);
        Assert.Equal(42, type.GetProperty("Health").GetValue(instance));
        Assert.Equal(1, type.GetProperty("InitCount").GetValue(instance));
        engine.Context.DestroyObject(owner);
        Assert.False(instance.Initialized);
    }

    [Fact]
    public void EntityDataChild_GeneratedEntityCreatesPublicOwnedInstance()
    {
        var dataRoot = CoreComponent.EntityDataComponent();
        var dataType = new Component { Namespace = "Game", ClassName = "Stats", BaseInheritedComponent = dataRoot };
        dataType.CustomProperties.Add(new CustomProperty { Name = "Health", TypeName = typeof(int).FullName, DefaultValue = 42 });
        var entityType = new Component { Namespace = "Game", ClassName = "Actor", BaseInheritedComponent = CoreComponent.EntityComponent() };
        var logicType = new Component { Namespace = "Game", ClassName = "Movement", BaseInheritedComponent = CoreComponent.LogicComponent() };
        var logicChild = new Component { Namespace = "Game", ClassName = "Movement", BaseInheritedComponent = CoreComponent.LogicComponent(), Public = true };
        entityType.Children.Add(logicChild);
        var child = new Component { Namespace = "Game", ClassName = "Stats", BaseInheritedComponent = dataRoot, Public = true };
        child.Properties.Add(new Property { Name = "ID", Value = "stats", ReadOnly = true });
        child.Properties.Add(new Property { Name = "Health", Type = typeof(int), Value = 75 });
        entityType.Children.Add(child);

        var (dataSource, dataGenerated) = new TestEntityDataCode(dataType).GenerateForTest();
        var (logicSource, logicGenerated) = new TestLogicCode(logicType).GenerateForTest();
        logicSource = logicSource.Replace("protected virtual void InternalInitialize()",
            "[TypeOEngine.Typedeaf.Core.Attributes.TypeOInject] public Stats Data { get; private set; }\nprotected virtual void InternalInitialize()");
        var (entitySource, entityGenerated) = new TestEntityCode(entityType).GenerateForTest();
        Assert.True(entityGenerated.IndexOf("CreateData<Game.Stats>", StringComparison.Ordinal)
            < entityGenerated.IndexOf("Logics.Create<Game.Movement>", StringComparison.Ordinal));
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES"))
            .Split(Path.PathSeparator)
            .Select(path => MetadataReference.CreateFromFile(path))
            .Append(MetadataReference.CreateFromFile(typeof(TypeOEngine.Typedeaf.Core.Entities.Entity).Assembly.Location));
        var compilation = CSharpCompilation.Create("GeneratedEntityDataChild",
            new[] { dataSource, dataGenerated, logicSource, logicGenerated, entitySource, entityGenerated }.Select(source => CSharpSyntaxTree.ParseText(source)),
            references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        using var assembly = new MemoryStream();
        var result = compilation.Emit(assembly);
        Assert.True(result.Success, string.Join(Environment.NewLine, result.Diagnostics));

        var actorType = Assembly.Load(assembly.ToArray()).GetType("Game.Actor", throwOnError: true);
        var engine = (TypeOEngine.Typedeaf.Core.Engine.TypeO)TypeOEngine.Typedeaf.Core.Engine.TypeO.Create<TypeOTest.TestGame>("EntityData child test");
        engine.Start();
        var scene = engine.Context.Game.Scenes.CreateScene<TypeOTest.InjectionScene>();
        var actor = scene.Entities.Create(actorType, "actor");
        var data = actorType.GetProperty("Stats").GetValue(actor);
        var logic = actorType.GetProperty("Movement").GetValue(actor);
        Assert.Same(data, logic.GetType().GetProperty("Data").GetValue(logic));
        Assert.Same(data, actor.GetType().GetMethod("GetData").MakeGenericMethod(data.GetType()).Invoke(actor, null));
        Assert.Equal(75, data.GetType().GetProperty("Health").GetValue(data));
        Assert.Same(data, engine.Context.GetTypeOObjectByID<TypeOEngine.Typedeaf.Core.Entities.EntityData>($"{scene.ID}/actor/stats"));
        actor.DestroyData((TypeOEngine.Typedeaf.Core.Entities.EntityData)data);
        Assert.Null(actorType.GetProperty("Stats").GetValue(actor));
        var replacement = actor.CreateData(data.GetType(), "stats");
        Assert.Same(replacement, actorType.GetProperty("Stats").GetValue(actor));
        actor.Remove();
        scene.Entities.ProcessRemovals();
        Assert.False(replacement.Initialized);
    }

    private sealed class TestEntityDataCode(Component component) : EntityDataCode(component)
    {
        public (string Source, string Generated) GenerateForTest()
        {
            Writer.TargetFile = TypeDFile;
            InitTypeDClass();
            Writer.TargetFile = BaseFile;
            InitClass();
            Generate();
            return (BaseFile.Output.ToString(), TypeDFile.Output.ToString());
        }
    }

    public static Project MakeProject()
    {
        var project = (Project)RuntimeHelpers.GetUninitializedObject(typeof(Project));
        typeof(Project).GetProperty(nameof(Project.ProjectName)).SetValue(project, "Game");
        typeof(Project).GetProperty(nameof(Project.Location)).SetValue(project, Path.GetTempPath());
        project.ComponentTree = new Tree();
        return project;
    }
}
