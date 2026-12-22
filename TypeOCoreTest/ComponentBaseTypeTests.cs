#nullable enable annotations

using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using System.Text.Json.Serialization;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Controls.Documents;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Themes.Fluent;
using Avalonia.VisualTree;
using TypeD;
using TypeD.Code;
using TypeD.Helpers;
using TypeD.Models.Data;
using TypeD.Models.Data.PropertyDefinitions;
using TypeD.Models.Data.Hooks;
using TypeD.Models.Interfaces;
using TypeD.Models.Providers.Interfaces;
using TypeD.ViewModel;
using TypeDCore.Code.Drawable;
using TypeDCore.Code.Entity;
using TypeDCore.Code.Game;
using TypeDCore.Components;
using TypeDCore.Models.Data.Hooks;
using TypeDCore.Models.Data;
using TypeDCore.Models.Data.PropertyDefinitions;
using TypeDCore.Models.Data.SettingContexts;
using TypeDCore.View.Dialogs.Project;
using TypeOEngine.Typedeaf.Core.Common;
using TypeOEngine.Typedeaf.Core.Attributes;
using TypeOEngine.Typedeaf.Core.Entities;
using TypeOEngine.Typedeaf.Core.Entities.Drawables;

namespace TypeOCoreTest;

/// <summary>
/// Pins down how the root engine type of a component is used, so that the way it is determined can be changed safely.
/// </summary>
[Collection("EditorStaticResources")]
public class ComponentBaseTypeTests
{
    private const string EntityName = "TypeOEngine.Typedeaf.Core.Entities.Entity";
    private const string DrawableName = "TypeOEngine.Typedeaf.Core.Entities.Drawables.Drawable";
    private const string SceneName = "TypeOEngine.Typedeaf.Core.Scene";
    private const string GameName = "TypeOEngine.Typedeaf.Core.Game";
    private const string WindowName = "TypeOEngine.Typedeaf.Core.Engine.Graphics.Window";
    private const string DrawStackName = "TypeOEngine.Typedeaf.Core.Engine.DrawStack";

    [Fact]
    public void LogicChildren_AreAllowedUnderGamesEntitiesScenesAndLogics()
    {
        var logic = Derive("Movement", CoreComponent.LogicComponent());
        logic.Template = new LogicComponentTemplate();
        foreach (var parent in new[] { CoreComponent.EntityComponent(), CoreComponent.SceneComponent(),
            Derive("Actor", CoreComponent.EntityComponent()), Derive("Level", CoreComponent.SceneComponent()),
            CoreComponent.LogicComponent(), logic })
        {
            parent.Template ??= parent.RootBaseComponent.Template;
            Assert.True(new FilterHelperProbe(parent).Accepts(logic));
            Assert.True(parent.Template.CanAddChild(logic));
        }

        var game = CoreComponent.GameComponent();
        var gameFilter = new FilterHelper();
        game.Template.ChildrenFilter(gameFilter);
        Assert.False(gameFilter.Filter(logic.RootBaseComponent.FullName));
        Assert.True(game.Template.CanAddChild(logic));

        foreach (var parent in new[] { CoreComponent.DrawableComponent(),
            CoreComponent.WindowComponent(), CoreComponent.DrawStackComponent() })
        {
            Assert.False(new FilterHelperProbe(parent).Accepts(logic));
            Assert.False(parent.Template.CanAddChild(logic));
        }

        Assert.True(logic.Template.CanHaveChildren);
        Assert.False(logic.Template.CanAddChild(CoreComponent.EntityComponent()));
    }

    [Fact]
    public void LogicStates_CanOnlyBeAddedUnderLogic()
    {
        var state = CoreComponent.LogicStateComponent();
        var logic = CoreComponent.LogicComponent();
        typeof(TypeD.Components.ComponentTemplate).GetProperty("Component").SetValue(logic.Template, logic);
        Assert.True(new FilterHelperProbe(logic).Accepts(state));
        Assert.True(logic.Template.CanAddChild(state));
        Assert.False(state.Template.CanHaveChildren);

        foreach (var parent in new[] { CoreComponent.EntityComponent(), CoreComponent.SceneComponent(), CoreComponent.GameComponent() })
        {
            typeof(TypeD.Components.ComponentTemplate).GetProperty("Component").SetValue(parent.Template, parent);
            Assert.False(new FilterHelperProbe(parent).Accepts(state));
            Assert.False(parent.Template.CanAddChild(state));
        }

        var owner = CoreComponent.EntityComponent();
        typeof(Component).GetProperty(nameof(Component.ParentComponent)).SetValue(logic, owner);
        Assert.False(logic.Template.CanAddChild(state));
        logic.Children.Add(state);
        logic.DefinitionChildren.Add(state);
        typeof(Component).GetProperty(nameof(Component.ParentComponent)).SetValue(state, logic);
        typeof(TypeD.Components.ComponentTemplate).GetProperty("Component").SetValue(state.Template, state);
        Assert.True(logic.Template.CanAddChild(state)); // An existing removed state can be restored.
        Assert.True(state.IsInherited);
        Assert.False(state.Template.CanOverrideInInstance);
        Assert.True(state.IsPropertyReadOnly(new Property { Name = "InitiallyActive" }));
    }

    [Fact]
    public void LogicChildren_GenerateNestedOverridesAndRemoval()
    {
        var scene = Derive("Level", CoreComponent.SceneComponent());
        var entity = Child("Actor", CoreComponent.EntityComponent(), false);
        var changed = Child("Movement", CoreComponent.LogicComponent(), true);
        changed.Properties.Add(new Property { Name = "Pause", Type = typeof(bool), Value = true });
        var removed = Child("OldMovement", CoreComponent.LogicComponent(), false);
        removed.Removed = true;
        var added = Child("NewMovement", CoreComponent.LogicComponent(), true);
        entity.Children.AddRange(new[] { changed, removed, added });
        entity.DefinitionChildren.AddRange(new[] { changed, removed });
        scene.Children.Add(entity);

        var output = GenerateSceneCode(scene);

        Assert.Contains("this.Actor.Logics.GetLogicByID<Game.Movement>", output);
        Assert.Contains("child1.Pause = true;", output);
        Assert.Contains("this.Actor.Logics.GetLogicByID<Game.OldMovement>", output);
        Assert.Contains("if (child2 != null) this.Actor.Logics.Destroy(child2);", output);
        Assert.Contains($"this.NewMovement = this.Actor.Logics.Create<Game.NewMovement>(id: \"{added.ID}\");", output);
        Assert.DoesNotContain("public Game.Movement Movement", output);
    }

    [Fact]
    public void LogicChildren_GenerateChildrenNestedUnderLogicInstances()
    {
        var scene = Derive("Level", CoreComponent.SceneComponent());
        var parent = Child("Movement", CoreComponent.LogicComponent(), true);
        var nested = Child("Sound", CoreComponent.LogicComponent(), true);
        nested.Properties.Add(new Property { Name = "Pause", Type = typeof(bool), Value = true });
        parent.Children.Add(nested);
        scene.Children.Add(parent);

        var output = GenerateSceneCode(scene);
        Assert.Contains("this.Sound = this.Movement.Logics.Create<Game.Sound>", output);
        Assert.Contains("this.Sound.Pause = true;", output);
    }

    [Fact]
    public void AddPropertyGroups_IncludeComponentPropertiesAndCustomPropertiesAcrossTheTree()
    {
        var baseComponent = new Component();
        baseComponent.Properties.Add(new Property { Group = "Transform" });
        var first = new Component { BaseInheritedComponent = baseComponent };
        first.Properties.Add(new Property { Group = "Stats" });
        first.CustomProperties.Add(new CustomProperty { Group = "Private", Access = CustomPropertyAccess.Private });
        var second = new Component();
        second.CustomProperties.Add(new CustomProperty { Group = "Stats", Access = CustomPropertyAccess.Protected });
        var child = new Component();
        child.Properties.Add(new Property { Group = "Rendering" });
        second.Children.Add(child);

        var viewModel = typeof(CoreComponent).Assembly.GetType("TypeDCore.ViewModel.Dialogs.Project.AddCustomPropertyViewModel", throwOnError: true);
        var getGroups = viewModel.GetMethod("GetGroups", BindingFlags.Static | BindingFlags.NonPublic);
        var groups = (List<string>)getGroups.Invoke(null, new object[] { new[] { first, second, baseComponent } });

        Assert.Equal(new[] { "Private", "Rendering", "Stats", "Transform" }, groups);
    }

    [Fact]
    public void EditPropertyDialog_LoadsExistingValuesWithoutChangingOriginal()
    {
        var existing = new CustomProperty
        {
            Name = "Health",
            TypeName = typeof(int).FullName,
            DefaultValue = 42,
            Description = "Hit points",
            Group = "Stats",
            Access = CustomPropertyAccess.Public
        };
        var viewModelType = typeof(CoreComponent).Assembly.GetType("TypeDCore.ViewModel.Dialogs.Project.AddCustomPropertyViewModel", throwOnError: true);
        var viewModel = Activator.CreateInstance(viewModelType, new object[]
        {
            null, new IPropertyDefinition[] { new TestIntDefinition() }, Array.Empty<string>(), Array.Empty<Component>(), existing
        });

        Assert.True((bool)viewModelType.GetMethod("Validate").Invoke(viewModel, null));
        var copy = (CustomProperty)viewModelType.GetMethod("Build").Invoke(viewModel, null);
        Assert.Equal(existing.Name, copy.Name);
        Assert.Equal(existing.TypeName, copy.TypeName);
        Assert.Equal(existing.DefaultValue, copy.DefaultValue);
        Assert.Equal(existing.Description, copy.Description);
        Assert.Equal(existing.Group, copy.Group);
        Assert.Equal(existing.Access, copy.Access);
        Assert.NotSame(existing, copy);
    }

    [Fact]
    public void AddProperty_RemembersFieldsWithoutNameAndDoesNotAffectEditing()
    {
        var settings = new PropertyCreationSettingContext();
        settings.TypeName.Value = typeof(int).FullName;
        settings.DefaultValueJson.Value = "42";
        settings.Description.Value = "Hit points";
        settings.Group.Value = "Stats";
        settings.Access.Value = CustomPropertyAccess.Protected;
        settings.RememberFields.Value = false;
        var type = typeof(CoreComponent).Assembly.GetType("TypeDCore.ViewModel.Dialogs.Project.AddCustomPropertyViewModel", true);
        var definitions = new IPropertyDefinition[] { new TestIntDefinition() };
        object Create(CustomProperty existing) => Activator.CreateInstance(type, new object[]
            { null, definitions, Array.Empty<string>(), Array.Empty<Component>(), existing, settings });
        object Get(object view, string name) => type.GetProperty(name).GetValue(view);

        var firstUse = Activator.CreateInstance(type, new object[]
            { null, definitions, Array.Empty<string>(), Array.Empty<Component>(), null, new PropertyCreationSettingContext() });
        Assert.True((bool)Get(firstUse, "RememberFields"));
        Assert.NotNull(Get(firstUse, "SelectedType"));
        Assert.Null(Get(firstUse, "Error"));
        var disabled = Create(null);
        Assert.Equal("General", Get(disabled, "Group"));
        Assert.Equal("Public", Get(disabled, "SelectedAccess"));
        Assert.False((bool)Get(disabled, "RememberFields"));

        settings.RememberFields.Value = true;
        var restored = Create(null);
        Assert.Equal("", Get(restored, "PropertyName"));
        Assert.Equal("Hit points", Get(restored, "Description"));
        Assert.Equal("Stats", Get(restored, "Group"));
        Assert.Equal("Protected", Get(restored, "SelectedAccess"));
        type.GetProperty("PropertyName").SetValue(restored, "Health");
        var built = (CustomProperty)type.GetMethod("Build").Invoke(restored, null);
        Assert.Equal(typeof(int).FullName, built.TypeName);
        Assert.Equal(42, built.DefaultValue);
        var existing = new CustomProperty { Name = "Other", TypeName = typeof(int).FullName, DefaultValue = 7 };
        var edit = Create(existing);
        Assert.False((bool)Get(edit, "IsAdding"));
        Assert.Equal("Other", Get(edit, "PropertyName"));
        Assert.Equal(7, ((CustomProperty)type.GetMethod("Build").Invoke(edit, null)).DefaultValue);

        settings.TypeName.Value = "Unavailable.Type";
        var unavailable = Create(null);
        Assert.Null(Get(unavailable, "SelectedType"));
        Assert.Contains("unavailable", (string)Get(unavailable, "Error"));
    }

    [Fact]
    public void AddProperty_RestoresStructuredDefaultValueAsItsOriginalType()
    {
        var value = new Vec2(3.5, -2);
        var settings = new PropertyCreationSettingContext();
        settings.RememberFields.Value = true;
        settings.TypeName.Value = typeof(Vec2).FullName;
        settings.DefaultValueJson.Value = JsonSerializer.Serialize(value, JSON.CreateOptions());
        var type = typeof(CoreComponent).Assembly.GetType("TypeDCore.ViewModel.Dialogs.Project.AddCustomPropertyViewModel", true);
        var view = Activator.CreateInstance(type, new object[]
        {
            null, new IPropertyDefinition[] { new TestValueDefinition<Vec2>() },
            Array.Empty<string>(), Array.Empty<Component>(), null, settings
        });
        type.GetProperty("PropertyName").SetValue(view, "Position");
        var property = (CustomProperty)type.GetMethod("Build").Invoke(view, null);
        Assert.Equal(value, Assert.IsType<Vec2>(property.DefaultValue));
    }

    [Fact]
    public void EditPropertyDialog_DoesNotReplaceAnUnavailableType()
    {
        var existing = new CustomProperty { Name = "Health", TypeName = "Unavailable.Type", DefaultValue = 42 };
        var viewModelType = typeof(CoreComponent).Assembly.GetType("TypeDCore.ViewModel.Dialogs.Project.AddCustomPropertyViewModel", throwOnError: true);
        var viewModel = Activator.CreateInstance(viewModelType, new object[]
        {
            null, new IPropertyDefinition[] { new TestIntDefinition() }, Array.Empty<string>(), Array.Empty<Component>(), existing
        });

        Assert.False((bool)viewModelType.GetMethod("Validate").Invoke(viewModel, null));
        Assert.Null(viewModelType.GetProperty("SelectedType").GetValue(viewModel));
    }

    [Fact]
    public void RemoveCustomProperty_RemovesOverridesAndUndoRestoresThem()
    {
        var owner = new Component { Namespace = "Game", ClassName = "Actor" };
        var custom = new CustomProperty { Name = "Health", TypeName = typeof(int).FullName, DefaultValue = 10 };
        owner.CustomProperties.Add(custom);
        var ownerProperty = new Property { Name = "Health", DeclaringTypeName = owner.FullName, Value = 10 };
        owner.Properties.Add(ownerProperty);
        owner.OveriddenProperties.Add(new Property(ownerProperty));

        var derived = new Component { Namespace = "Game", ClassName = "Enemy", BaseInheritedComponent = owner };
        var derivedProperty = new Property { Name = "Health", DeclaringTypeName = owner.FullName, Value = 25 };
        derived.Properties.Add(derivedProperty);
        derived.OveriddenProperties.Add(new Property { Name = "Health", DeclaringTypeName = owner.FullName, Value = 10 });
        var unrelated = new Property { Name = "Health", DeclaringTypeName = "Game.Other", Value = 99 };
        var other = new Component { Namespace = "Game", ClassName = "Other" };
        other.Properties.Add(unrelated);
        var parent = new Component { Namespace = "Game", ClassName = "Scene" };
        var instance = new Component { Namespace = "Game", ClassName = "Actor" };
        instance.CustomProperties.Add(new CustomProperty(custom));
        var instanceProperty = new Property { Name = "Health", DeclaringTypeName = owner.FullName, Value = 30 };
        instance.Properties.Add(instanceProperty);
        instance.OveriddenProperties.Add(new Property { Name = "Health", DeclaringTypeName = owner.FullName, Value = 10 });
        parent.Children.Add(instance);

        var planType = typeof(CoreComponent).Assembly.GetType("TypeDCore.Commands.RemoveCustomPropertyPlan", throwOnError: true);
        var plan = Activator.CreateInstance(planType, new object[] { new[] { owner, derived, other, parent }, owner.FullName, "Health" });
        planType.GetMethod("Apply").Invoke(plan, null);

        Assert.Empty(owner.CustomProperties);
        Assert.Empty(owner.Properties);
        Assert.Empty(derived.Properties);
        Assert.Empty(derived.OveriddenProperties);
        Assert.Empty(instance.Properties);
        Assert.Empty(instance.CustomProperties);
        Assert.Same(unrelated, Assert.Single(other.Properties));
        Assert.True(owner.IsRemovedCustomProperty(owner.FullName, "Health"));
        Assert.True(derived.IsRemovedCustomProperty(owner.FullName, "Health"));

        planType.GetMethod("Undo").Invoke(plan, null);
        Assert.Same(custom, Assert.Single(owner.CustomProperties));
        Assert.Same(ownerProperty, Assert.Single(owner.Properties));
        Assert.Same(derivedProperty, Assert.Single(derived.Properties));
        Assert.Same(instanceProperty, Assert.Single(instance.Properties));
        Assert.Equal(30, instance.Properties[0].Value);
        Assert.Equal(10, Assert.Single(derived.OveriddenProperties).Value);
        Assert.False(owner.IsRemovedCustomProperty(owner.FullName, "Health"));

        planType.GetMethod("Apply").Invoke(plan, null);
        Assert.Empty(owner.CustomProperties);
        Assert.True(owner.IsRemovedCustomProperty(owner.FullName, "Health"));
    }

    [Fact]
    public void EditCustomProperty_UpdatesOverridesAndRestoresThemOnUndo()
    {
        var owner = new Component { Namespace = "Game", ClassName = "Actor" };
        var old = new CustomProperty { Name = "Health", TypeName = typeof(int).FullName, DefaultValue = 10, Group = "Stats" };
        owner.CustomProperties.Add(old);
        owner.Properties.Add(new Property { Name = old.Name, Type = typeof(int), DeclaringTypeName = owner.FullName, Value = 10 });
        owner.OveriddenProperties.Add(new Property(owner.Properties[0]));
        var derived = new Component { Namespace = "Game", ClassName = "Enemy", BaseInheritedComponent = owner };
        derived.Properties.Add(new Property { Name = old.Name, Type = typeof(int), DeclaringTypeName = owner.FullName, Value = 25 });
        derived.OveriddenProperties.Add(new Property { Name = old.Name, Type = typeof(int), DeclaringTypeName = owner.FullName, Value = 10 });
        var replacement = new CustomProperty { Name = "HitPoints", TypeName = typeof(double).FullName, DefaultValue = 12.0, Group = "Combat" };
        var type = typeof(CoreComponent).Assembly.GetType("TypeDCore.Commands.EditCustomPropertyPlan", throwOnError: true);
        var plan = Activator.CreateInstance(type, new object[] { new[] { owner, derived }, owner.FullName, old, replacement, typeof(double) });

        type.GetMethod("Apply").Invoke(plan, null);
        Assert.Equal("HitPoints", old.Name);
        Assert.Equal("Combat", owner.Properties[0].Group);
        Assert.Equal(12.0, owner.Properties[0].Value);
        Assert.Equal(25.0, derived.Properties[0].Value);
        Assert.Equal(12.0, derived.OveriddenProperties[0].Value);
        Assert.True(owner.IsRemovedCustomProperty(owner.FullName, "Health"));

        type.GetMethod("Undo").Invoke(plan, null);
        Assert.Equal("Health", old.Name);
        Assert.Equal(10, owner.Properties[0].Value);
        Assert.Equal(25, derived.Properties[0].Value);
        Assert.False(owner.IsRemovedCustomProperty(owner.FullName, "Health"));
    }

    [Fact]
    public void EditCustomProperty_UsesDefaultForUnconvertibleValues()
    {
        var owner = new Component { Namespace = "Game", ClassName = "Actor" };
        var old = new CustomProperty { Name = "Label", TypeName = typeof(string).FullName, DefaultValue = "10" };
        owner.CustomProperties.Add(old);
        owner.Properties.Add(new Property { Name = old.Name, Type = typeof(string), DeclaringTypeName = owner.FullName, Value = "invalid" });
        owner.OveriddenProperties.Add(new Property { Name = old.Name, Type = typeof(string), DeclaringTypeName = owner.FullName, Value = "10" });
        var replacement = new CustomProperty { Name = "Label", TypeName = typeof(int).FullName, DefaultValue = 1 };
        var type = typeof(CoreComponent).Assembly.GetType("TypeDCore.Commands.EditCustomPropertyPlan", throwOnError: true);
        var plan = Activator.CreateInstance(type, new object[] { new[] { owner }, owner.FullName, old, replacement, typeof(int) });
        type.GetMethod("Apply").Invoke(plan, null);
        Assert.Equal(1, owner.Properties[0].Value);
        type.GetMethod("Undo").Invoke(plan, null);
        Assert.Equal("invalid", owner.Properties[0].Value);
        type.GetMethod("Apply").Invoke(plan, null);
        Assert.Equal(1, owner.Properties[0].Value);
    }

    [Fact]
    public void EditCustomProperty_DefaultChangePreservesDifferentInheritedBaseline()
    {
        var owner = new Component { Namespace = "Game", ClassName = "Actor" };
        var old = new CustomProperty { Name = "Health", TypeName = typeof(int).FullName, DefaultValue = 10 };
        owner.CustomProperties.Add(old);
        owner.Properties.Add(new Property { Name = old.Name, Type = typeof(int), DeclaringTypeName = owner.FullName, Value = 10 });
        owner.OveriddenProperties.Add(new Property(owner.Properties[0]));
        var derived = new Component { Namespace = "Game", ClassName = "Enemy", BaseInheritedComponent = owner };
        derived.Properties.Add(new Property { Name = old.Name, Type = typeof(int), DeclaringTypeName = owner.FullName, Value = 8 });
        derived.OveriddenProperties.Add(new Property(derived.Properties[0]));
        var replacement = new CustomProperty { Name = old.Name, TypeName = old.TypeName, DefaultValue = 12 };
        var type = typeof(CoreComponent).Assembly.GetType("TypeDCore.Commands.EditCustomPropertyPlan", throwOnError: true);
        var plan = Activator.CreateInstance(type, new object[] { new[] { owner, derived }, owner.FullName, old, replacement, typeof(int) });

        type.GetMethod("Apply").Invoke(plan, null);
        Assert.Equal(12, owner.Properties[0].Value);
        Assert.Equal(12, owner.OveriddenProperties[0].Value);
        Assert.Equal(8, derived.Properties[0].Value);
        Assert.Equal(8, derived.OveriddenProperties[0].Value);
        Assert.False(derived.HasPropertyOverridesFor("Health"));

        type.GetMethod("Undo").Invoke(plan, null);
        Assert.Equal(10, owner.OveriddenProperties[0].Value);
        Assert.Equal(8, derived.OveriddenProperties[0].Value);
    }

    [Fact]
    public void EditCustomProperty_UpdatesUnconvertibleBaselinesWithoutExtraConfirmation()
    {
        var owner = new Component { Namespace = "Game", ClassName = "Actor" };
        var old = new CustomProperty { Name = "Label", TypeName = typeof(string).FullName, DefaultValue = "0" };
        owner.CustomProperties.Add(old);
        owner.Properties.Add(new Property { Name = old.Name, Type = typeof(string), DeclaringTypeName = owner.FullName, Value = "invalid" });
        owner.OveriddenProperties.Add(new Property { Name = old.Name, Type = typeof(string), DeclaringTypeName = owner.FullName, Value = "invalid" });
        var derived = new Component { Namespace = "Game", ClassName = "Enemy", BaseInheritedComponent = owner };
        derived.Properties.Add(new Property { Name = old.Name, Type = typeof(string), DeclaringTypeName = owner.FullName, Value = "25" });
        derived.OveriddenProperties.Add(new Property { Name = old.Name, Type = typeof(string), DeclaringTypeName = owner.FullName, Value = "other" });
        var replacement = new CustomProperty { Name = "Label", TypeName = typeof(int).FullName, DefaultValue = 3 };
        var type = typeof(CoreComponent).Assembly.GetType("TypeDCore.Commands.EditCustomPropertyPlan", throwOnError: true);
        var plan = Activator.CreateInstance(type, new object[] { new[] { owner, derived }, owner.FullName, old, replacement, typeof(int) });
        var values = ((System.Collections.IEnumerable)type.GetProperty("Values").GetValue(plan)).Cast<object>();
        var value = values.Single(item => ReferenceEquals(item.GetType().GetProperty("Property").GetValue(item), owner.Properties[0]));
        value.GetType().GetProperty("Replacement").SetValue(value, 42);

        type.GetMethod("Apply").Invoke(plan, null);
        Assert.Equal(42, owner.Properties[0].Value);
        Assert.Equal(42, owner.OveriddenProperties[0].Value);
        Assert.False(owner.HasPropertyOverridesFor("Label"));
        Assert.Equal(25, derived.Properties[0].Value);
        Assert.Equal(3, derived.OveriddenProperties[0].Value);
        Assert.True(derived.HasPropertyOverridesFor("Label"));

        type.GetMethod("Undo").Invoke(plan, null);
        Assert.Equal("invalid", owner.OveriddenProperties[0].Value);
        Assert.Equal("other", derived.OveriddenProperties[0].Value);
        type.GetMethod("Apply").Invoke(plan, null);
        Assert.Equal(42, owner.OveriddenProperties[0].Value);
        Assert.Equal(3, derived.OveriddenProperties[0].Value);
    }

    [Fact]
    public void EditCustomProperty_RemovingPublicAccessRemovesValuesAndUndoRestoresThem()
    {
        var owner = new Component { Namespace = "Game", ClassName = "Actor" };
        var old = new CustomProperty { Name = "Health", TypeName = typeof(int).FullName, DefaultValue = 10 };
        owner.CustomProperties.Add(old);
        owner.Properties.Add(new Property { Name = old.Name, Type = typeof(int), DeclaringTypeName = owner.FullName, Value = 20 });
        owner.OveriddenProperties.Add(new Property { Name = old.Name, Type = typeof(int), DeclaringTypeName = owner.FullName, Value = 10 });
        var replacement = new CustomProperty(old) { Access = CustomPropertyAccess.Private };
        var type = typeof(CoreComponent).Assembly.GetType("TypeDCore.Commands.EditCustomPropertyPlan", throwOnError: true);
        var plan = Activator.CreateInstance(type, new object[] { new[] { owner }, owner.FullName, old, replacement, typeof(int) });
        type.GetMethod("Apply").Invoke(plan, null);
        Assert.Empty(owner.Properties);
        Assert.Empty(owner.OveriddenProperties);
        Assert.Equal(CustomPropertyAccess.Private, old.Access);
        type.GetMethod("Undo").Invoke(plan, null);
        Assert.Equal(20, Assert.Single(owner.Properties).Value);
        Assert.Equal(CustomPropertyAccess.Public, old.Access);
    }

    [Fact]
    public void EditCustomProperty_RejectsConflictingDerivedProperty()
    {
        var owner = new Component { Namespace = "Game", ClassName = "Actor" };
        var old = new CustomProperty { Name = "Health", TypeName = typeof(int).FullName, DefaultValue = 10 };
        owner.CustomProperties.Add(old);
        owner.Properties.Add(new Property { Name = old.Name, DeclaringTypeName = owner.FullName });
        var derived = new Component { Namespace = "Game", ClassName = "Enemy", BaseInheritedComponent = owner };
        derived.Properties.Add(new Property { Name = old.Name, DeclaringTypeName = owner.FullName });
        derived.CustomProperties.Add(new CustomProperty { Name = "HitPoints", Access = CustomPropertyAccess.Private });
        var replacement = new CustomProperty(old) { Name = "HitPoints" };
        var type = typeof(CoreComponent).Assembly.GetType("TypeDCore.Commands.EditCustomPropertyPlan", throwOnError: true);
        Assert.IsType<InvalidOperationException>(Assert.Throws<TargetInvocationException>(() =>
            Activator.CreateInstance(type, new object[] { new[] { owner, derived }, owner.FullName, old, replacement, typeof(int) })).InnerException);
    }

    [Fact]
    public void RemoveCustomProperty_OnlyOffersActionForOwnEditableCustomProperties()
    {
        var component = new Component { Namespace = "Game", ClassName = "Actor" };
        component.CustomProperties.Add(new CustomProperty { Name = "Health" });
        var property = new Property { Name = "Health", DeclaringTypeName = component.FullName };
        component.Properties.Add(property);
        var command = typeof(CoreComponent).Assembly.GetType("TypeDCore.Commands.RemoveCustomPropertyCommand", throwOnError: true);
        var canRemove = command.GetMethod("CanRemove", BindingFlags.Static | BindingFlags.NonPublic);
        bool CanRemove(Component owner, Property candidate) => (bool)canRemove.Invoke(null, new object[] { owner, candidate });

        Assert.True(CanRemove(component, property));
        property.DeclaringTypeName = "Game.Base";
        Assert.False(CanRemove(component, property));
        property.DeclaringTypeName = component.FullName;
        component.ReadOnly = true;
        Assert.False(CanRemove(component, property));
        component.ReadOnly = false;
        component.CustomProperties.Clear();
        Assert.False(CanRemove(component, property));
    }

    [Fact]
    public void PropertyContextMenu_OffersRemoveOnlyForOwnCustomProperty()
    {
        var initializerType = typeof(CoreComponent).Assembly.GetType("TypeDCore.TypeDCoreInitializer", throwOnError: true);
        var initializer = Activator.CreateInstance(initializerType, nonPublic: true);
        var commandType = typeof(CoreComponent).Assembly.GetType("TypeDCore.Commands.RemoveCustomPropertyCommand", throwOnError: true);
        initializerType.GetProperty("RemoveCustomPropertyCommand", BindingFlags.Instance | BindingFlags.NonPublic)
            .SetValue(initializer, RuntimeHelpers.GetUninitializedObject(commandType));
        var editType = typeof(CoreComponent).Assembly.GetType("TypeDCore.Commands.EditCustomPropertyCommand", throwOnError: true);
        initializerType.GetProperty("EditCustomPropertyCommand", BindingFlags.Instance | BindingFlags.NonPublic)
            .SetValue(initializer, RuntimeHelpers.GetUninitializedObject(editType));
        var component = new Component { Namespace = "Game", ClassName = "Actor" };
        component.CustomProperties.Add(new CustomProperty { Name = "Health" });
        var property = new Property { Name = "Health", DeclaringTypeName = component.FullName };
        component.Properties.Add(property);
        var hook = new PropertyContextMenuHook
        {
            Project = (Project)RuntimeHelpers.GetUninitializedObject(typeof(Project)),
            Component = component,
            Property = property
        };
        var handler = initializerType.GetMethod("PropertyContextMenuRequested", BindingFlags.Instance | BindingFlags.NonPublic);
        handler.Invoke(initializer, new object[] { hook });
        Assert.Equal(new[] { "Edit _Property", "Remove _Property" }, hook.Menu.Items.Select(item => item.Name));

        property.DeclaringTypeName = "Game.Base";
        var inherited = new PropertyContextMenuHook { Project = hook.Project, Component = component, Property = property };
        handler.Invoke(initializer, new object[] { inherited });
        Assert.Empty(inherited.Menu.Items);
    }

    [Fact]
    public void RemovePropertyPreview_FindsPossibleSourceReferencesWithoutBuildOutput()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"TypeORemoveProperty-{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Combine(directory, "bin"));
        try
        {
            File.WriteAllText(Path.Combine(directory, "Actor.cs"), "actor.Health = 10;");
            File.WriteAllText(Path.Combine(directory, "Other.cs"), "actor.HealthPoints = 10;");
            File.WriteAllText(Path.Combine(directory, "bin", "Generated.cs"), "actor.Health = 10;");
            var commandType = typeof(CoreComponent).Assembly.GetType("TypeDCore.Commands.RemoveCustomPropertyCommand", throwOnError: true);
            var find = commandType.GetMethod("FindPossibleCodeReferences", BindingFlags.Static | BindingFlags.NonPublic);
            var paths = (IEnumerable<string>)find.Invoke(null, new object[] { directory, "Health" });

            Assert.Equal(new[] { "Actor.cs" }, paths.ToArray());
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public void RemovedProperty_IsNotExtractedFromStaleCompiledType()
    {
        var type = typeof(CompiledPropertyOwner);
        var component = new Component
        {
            Namespace = type.Namespace,
            ClassName = type.FullName.Substring(type.Namespace.Length + 1)
        };
        component.RemovedCustomProperties.Add("Health");
        var initializerType = typeof(CoreComponent).Assembly.GetType("TypeDCore.TypeDCoreInitializer", throwOnError: true);
        var initializer = Activator.CreateInstance(initializerType, nonPublic: true);
        var modelType = typeof(TypeDInit).Assembly.GetType("TypeD.Models.ComponentModel", throwOnError: true);
        var propertyModelType = typeof(TypeDInit).Assembly.GetType("TypeD.Models.PropertyModel", throwOnError: true);
        initializerType.GetProperty("ComponentModel", BindingFlags.Instance | BindingFlags.NonPublic)
            .SetValue(initializer, Activator.CreateInstance(modelType, nonPublic: true));
        initializerType.GetProperty("PropertyModel", BindingFlags.Instance | BindingFlags.NonPublic)
            .SetValue(initializer, Activator.CreateInstance(propertyModelType, nonPublic: true));
        var extract = initializerType.GetMethod("ExtractProperties");

        var removed = new ExtractPropertiesHook(component);
        extract.Invoke(initializer, new object[] { removed });
        Assert.DoesNotContain(removed.Properties, property => property.Name == "Health");

        component.CustomProperties.Add(new CustomProperty { Name = "Health" });
        var readded = new ExtractPropertiesHook(component);
        extract.Invoke(initializer, new object[] { readded });
        Assert.Contains(readded.Properties, property => property.Name == "Health");

        component.CustomProperties[0].Access = CustomPropertyAccess.Private;
        var privateProperty = new ExtractPropertiesHook(component);
        extract.Invoke(initializer, new object[] { privateProperty });
        Assert.DoesNotContain(privateProperty.Properties, property => property.Name == "Health");
    }

    public sealed class CompiledPropertyOwner
    {
        [TypeOProperty]
        public int Health { get; set; }
    }

    private sealed class TestIntDefinition : IPropertyDefinition
    {
        public Type Type => typeof(int);
        public Type ValueType => typeof(int);
        public Type PropertyTemplateType => typeof(int);
        public JsonConverter JsonConverter => null;
        public IDataTemplate CreateTemplate() => null;
        public string ToCode(object value) => value.ToString();
        public PropertyNode CreateNode(Component component, Property property, Action<PropertyNode, object> valueChanged)
            => new Int32PropertyNode(component, property, valueChanged);
    }

    private sealed class TestValueDefinition<T> : IPropertyDefinition
    {
        public Type Type => typeof(T);
        public Type ValueType => typeof(T);
        public Type PropertyTemplateType => typeof(T);
        public JsonConverter JsonConverter => null;
        public IDataTemplate CreateTemplate() => null;
        public string ToCode(object value) => value.ToString();
        public PropertyNode CreateNode(Component component, Property property, Action<PropertyNode, object> valueChanged)
            => new PropertyNode(component, property, valueChanged);
    }

    [Fact]
    public Task EnginePropertyTemplates_LoadWithoutEditorAssembly() =>
        AvaloniaTestSession.Run(VerifyEnginePropertyTemplates);

    private static void VerifyEnginePropertyTemplates()
    {
        VerifyCustomPropertyDialogLayout();
        Assert.NotNull(new Vec2PropertyDefinition().CreateTemplate());
        Assert.NotNull(new Vec2iPropertyDefinition().CreateTemplate());
        Assert.NotNull(new ColorPropertyDefinition().CreateTemplate());
        Assert.NotNull(new ContentPropertyDefinition(null).CreateTemplate());

        var owner = new Component { Namespace = "Game", ClassName = "Actor" };
        var original = new CustomProperty { Name = "Health", TypeName = typeof(string).FullName, DefaultValue = "10" };
        owner.CustomProperties.Add(original);
        owner.Properties.Add(new Property { Name = "Health", Type = typeof(string), DeclaringTypeName = owner.FullName, Value = "invalid" });
        owner.OveriddenProperties.Add(new Property { Name = "Health", Type = typeof(string), DeclaringTypeName = owner.FullName, Value = "baseline-only" });
        var scene = new Component { Namespace = "Game", ClassName = "Scene" };
        var parent = new Component { Namespace = "Game", ClassName = "Container" };
        parent.Properties.Add(new Property { Name = "Name", Value = "Enemies" });
        parent.Properties.Add(new Property { Name = "ID", Value = "parent-id" });
        var child = new Component { Namespace = "Game", ClassName = "Actor" };
        child.Properties.Add(new Property { Name = "ID", Value = "child-id" });
        child.Properties.Add(new Property { Name = "Health", Type = typeof(string), DeclaringTypeName = owner.FullName, Value = "20" });
        child.OveriddenProperties.Add(new Property { Name = "Health", Type = typeof(string), DeclaringTypeName = owner.FullName, Value = "10" });
        parent.Children.Add(child);
        scene.Children.Add(parent);
        var derived = new Component { Namespace = "Game", ClassName = "Enemy", BaseInheritedComponent = owner };
        derived.Properties.Add(new Property { Name = "Health", Type = typeof(string), DeclaringTypeName = owner.FullName, Value = "invalid" });
        var game = new Component { Namespace = "Game", ClassName = "Game" };
        var sceneInstance = new Component { Namespace = "Game", ClassName = "Scene" };
        var parentInstance = new Component { Namespace = "Game", ClassName = "Container" };
        var inheritedChild = new Component { Namespace = "Game", ClassName = "Actor" };
        inheritedChild.Properties.Add(new Property { Name = "Health", Type = typeof(string), DeclaringTypeName = owner.FullName, Value = "20" });
        inheritedChild.OveriddenProperties.Add(new Property(inheritedChild.Properties[0]));
        parentInstance.Children.Add(inheritedChild);
        parentInstance.DefinitionChildren.Add(inheritedChild);
        sceneInstance.Children.Add(parentInstance);
        sceneInstance.DefinitionChildren.Add(parentInstance);
        game.Children.Add(sceneInstance);
        var roots = new[] { owner, scene, derived, game };
        var dialogType = typeof(CoreComponent).Assembly.GetType("TypeDCore.View.Dialogs.Project.PropertyChangePreviewDialog", throwOnError: true);
        var removeType = typeof(CoreComponent).Assembly.GetType("TypeDCore.Commands.RemoveCustomPropertyPlan", throwOnError: true);
        var removePlan = Activator.CreateInstance(removeType, new object[] { roots, owner.FullName, "Health" });
        var removal = (Window)Activator.CreateInstance(dialogType, BindingFlags.Instance | BindingFlags.NonPublic, null,
            new object[] { "Game.Actor.Health", removePlan, new[] { "Actor.cs" } }, null);
        Assert.Contains("Game.Actor.Health", removal.FindControl<TextBlock>("message").Text);
        Assert.Contains("manual changes", removal.FindControl<TextBlock>("message").Text);
        Assert.Equal("_Remove", removal.FindControl<Button>("confirmButton").Content);
        var groups = removal.FindControl<ItemsControl>("componentGroups").ItemsSource.Cast<object>().ToList();
        Assert.Equal(new[] { "Game.Scene", "Game.Enemy" },
            groups.Select(group => (string)group.GetType().GetProperty("Name").GetValue(group)));
        Assert.False(removal.FindControl<TextBlock>("noComponentReferences").IsVisible);
        var sceneRows = ((System.Collections.IEnumerable)groups[0].GetType().GetProperty("Rows").GetValue(groups[0])).Cast<object>().ToList();
        var sceneRow = Assert.Single(sceneRows);
        var nodePath = (string)sceneRow.GetType().GetProperty("NodePath").GetValue(sceneRow);
        Assert.Contains("Enemies", nodePath);
        Assert.Contains("Actor", nodePath);
        Assert.Contains(Environment.NewLine, nodePath);
        Assert.DoesNotContain("-id", nodePath);
        Assert.Equal("(removed)", sceneRow.GetType().GetProperty("NewValue").GetValue(sceneRow));
        Assert.Single(removal.FindControl<ItemsControl>("sources").ItemsSource.Cast<object>());
        var groupView = removal.FindControl<ItemsControl>("componentGroups").ItemTemplate.Build(groups[0]);
        groupView.DataContext = groups[0];
        groupView.Measure(new Size(900, 600));
        groupView.Arrange(new Rect(0, 0, 900, 600));
        Assert.Contains(groupView.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "Game.Scene");
        var rowView = Assert.Single(groupView.GetVisualDescendants().OfType<ItemsControl>()).ItemTemplate.Build(sceneRow);
        rowView.DataContext = sceneRow;
        rowView.Measure(new Size(900, 600));
        rowView.Arrange(new Rect(0, 0, 900, 600));
        Assert.Contains(rowView.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == nodePath);
        Assert.Contains(rowView.GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "(removed)");
        var derivedRows = ((System.Collections.IEnumerable)groups[1].GetType().GetProperty("Rows").GetValue(groups[1])).Cast<object>().ToList();
        Assert.Single(derivedRows);

        inheritedChild.Properties[0].Value = "25";
        var removalWithOverride = (Window)Activator.CreateInstance(dialogType, BindingFlags.Instance | BindingFlags.NonPublic, null,
            new object[] { "Game.Actor.Health", removePlan, Array.Empty<string>() }, null);
        var groupsWithOverride = removalWithOverride.FindControl<ItemsControl>("componentGroups").ItemsSource.Cast<object>().ToList();
        var gameGroup = Assert.Single(groupsWithOverride, group => (string)group.GetType().GetProperty("Name").GetValue(group) == "Game.Game");
        var gameRow = Assert.Single(((System.Collections.IEnumerable)gameGroup.GetType().GetProperty("Rows").GetValue(gameGroup)).Cast<object>());
        Assert.Equal("25", gameRow.GetType().GetProperty("OldValue").GetValue(gameRow));
        inheritedChild.Properties[0].Value = "20";

        var replacement = new CustomProperty(original) { TypeName = typeof(int).FullName, DefaultValue = 1 };
        var planType = typeof(CoreComponent).Assembly.GetType("TypeDCore.Commands.EditCustomPropertyPlan", throwOnError: true);
        var plan = Activator.CreateInstance(planType, new object[] { roots, owner.FullName, original, replacement, typeof(int) });
        var edit = (Window)Activator.CreateInstance(dialogType, BindingFlags.Instance | BindingFlags.NonPublic, null,
            new object[] { plan, new TestIntDefinition(), true, false, false }, null);
        var editGroups = edit.FindControl<ItemsControl>("componentGroups").ItemsSource.Cast<object>().ToList();
        Assert.DoesNotContain(editGroups, group => (string)group.GetType().GetProperty("Name").GetValue(group) == "Game.Game");
        Assert.Equal(new[] { "Game.Scene", "Game.Enemy" },
            editGroups.Select(group => (string)group.GetType().GetProperty("Name").GetValue(group)));
        Assert.Contains("User-authored C# code is not changed", edit.FindControl<TextBlock>("message").Text);
        var editDerivedRows = ((System.Collections.IEnumerable)editGroups[1].GetType().GetProperty("Rows").GetValue(editGroups[1])).Cast<object>().ToList();
        var valueRow = Assert.Single(editDerivedRows);
        Assert.DoesNotContain("could not be converted", edit.FindControl<TextBlock>("message").Text);
        Assert.Equal("invalid", valueRow.GetType().GetProperty("OldValue").GetValue(valueRow));
        var valueNode = (PropertyNode)valueRow.GetType().GetProperty("Node").GetValue(valueRow);
        Assert.Equal(1, valueNode.Value);
        dialogType.GetMethod("Apply_Click", BindingFlags.Instance | BindingFlags.NonPublic)
            .Invoke(edit, new object[] { edit, new RoutedEventArgs() });
        Assert.True(string.IsNullOrEmpty(edit.FindControl<TextBlock>("error").Text));
        Assert.Equal("invalid", owner.Properties[0].Value);
        valueNode.Value = 15;
        var editGroupView = edit.FindControl<ItemsControl>("componentGroups").ItemTemplate.Build(editGroups[1]);
        editGroupView.DataContext = editGroups[1];
        var editRow = Assert.Single(editGroupView.GetVisualDescendants().OfType<ItemsControl>()).ItemTemplate.Build(valueRow);
        editRow.DataContext = valueRow;
        Assert.Empty(editRow.GetVisualDescendants().OfType<CheckBox>());
        planType.GetMethod("Apply").Invoke(plan, null);
        Assert.Equal(1, owner.Properties.Single(property => property.Name == "Health").Value);
        Assert.Equal(15, derived.Properties.Single(property => property.Name == "Health").Value);
        Assert.Equal(1, owner.OveriddenProperties.Single(property => property.Name == "Health").Value);
        Assert.Equal(20, child.Properties.Single(property => property.Name == "Health").Value);
        Assert.Equal(20, inheritedChild.Properties[0].Value);
        planType.GetMethod("Undo").Invoke(plan, null);
        Assert.Equal("20", inheritedChild.Properties[0].Value);

        var ownerOnlyPlan = Activator.CreateInstance(planType, new object[] { new[] { owner }, owner.FullName, original, replacement, typeof(int) });
        var ownerOnlyEdit = (Window)Activator.CreateInstance(dialogType, BindingFlags.Instance | BindingFlags.NonPublic, null,
            new object[] { ownerOnlyPlan, new TestIntDefinition(), true, false, false }, null);
        Assert.Empty(ownerOnlyEdit.FindControl<ItemsControl>("componentGroups").ItemsSource.Cast<object>());
        Assert.True(ownerOnlyEdit.FindControl<TextBlock>("noComponentReferences").IsVisible);
        planType.GetMethod("Apply").Invoke(ownerOnlyPlan, null);
        Assert.Equal(1, owner.Properties[0].Value);
        planType.GetMethod("Undo").Invoke(ownerOnlyPlan, null);

        var ownerOnlyRemovePlan = Activator.CreateInstance(removeType, new object[] { new[] { owner }, owner.FullName, "Health" });
        var ownerOnlyRemoval = (Window)Activator.CreateInstance(dialogType, BindingFlags.Instance | BindingFlags.NonPublic, null,
            new object[] { "Game.Actor.Health", ownerOnlyRemovePlan, Array.Empty<string>() }, null);
        Assert.Empty(ownerOnlyRemoval.FindControl<ItemsControl>("componentGroups").ItemsSource.Cast<object>());
        Assert.True(ownerOnlyRemoval.FindControl<TextBlock>("noComponentReferences").IsVisible);
        removeType.GetMethod("Apply").Invoke(ownerOnlyRemovePlan, null);
        Assert.Empty(owner.Properties);
        removeType.GetMethod("Undo").Invoke(ownerOnlyRemovePlan, null);
        Assert.Equal("invalid", Assert.Single(owner.Properties).Value);
    }

    private static void VerifyCustomPropertyDialogLayout()
    {
        var theme = new FluentTheme();
        Application.Current.Styles.Add(theme);
        var resources = DispatchProxy.Create<IResourceModel, ResourceProxy>();
        var notifyType = typeof(Component).Assembly.GetType("TypeD.Models.UINotifyModel", throwOnError: true);
        ((ResourceProxy)resources).UINotify = (IUINotifyModel)Activator.CreateInstance(notifyType);
        var resourceProperty = typeof(ViewModelBase).GetProperty(nameof(ViewModelBase.ResourceModel));
        var previousResources = resourceProperty.GetValue(null);
        resourceProperty.SetValue(null, resources);
        try
        {
            var definitions = new IPropertyDefinition[] { new TestIntDefinition() };
            foreach (var existing in new CustomProperty?[]
            {
                null,
                new CustomProperty { Name = "Health", TypeName = typeof(int).FullName, DefaultValue = 10 }
            })
            {
                var dialog = new AddCustomPropertyDialog(definitions, Array.Empty<string>(), Array.Empty<Component>(), existing);
                var root = (Grid)dialog.Content;
                var fields = dialog.FindControl<ScrollViewer>("propertyFields");
                var footer = dialog.FindControl<Grid>("buttonPanel");
                var rememberProperty = dialog.FindControl<CheckBox>("rememberFields");
                Assert.Equal(existing == null, rememberProperty.IsVisible);
                if (existing == null)
                {
                    Assert.True(rememberProperty.IsChecked);
                    rememberProperty.IsChecked = false;
                    Assert.Equal(false, dialog.DataContext.GetType().GetProperty("RememberFields").GetValue(dialog.DataContext));
                }
                var cancel = dialog.FindControl<Button>("cancelButton");
                var submit = dialog.FindControl<Button>("submitButton");
                foreach (var size in new[] { new Size(300, 220), new Size(450, 640) })
                {
                    root.Measure(size);
                    root.Arrange(new Rect(size));
                    Assert.True(fields.Bounds.Bottom <= footer.Bounds.Top);
                    Assert.True(footer.Bounds.Bottom <= root.Bounds.Height,
                        $"Footer {footer.Bounds}, root {root.Bounds}, requested {size}");
                    if (existing == null)
                    {
                        Assert.True(rememberProperty.Bounds.Right <= cancel.Bounds.Left);
                        Assert.True(rememberProperty.Bounds.Top < cancel.Bounds.Bottom && cancel.Bounds.Top < rememberProperty.Bounds.Bottom);
                        var label = Assert.IsType<AccessText>(rememberProperty.Content);
                        var labelOrigin = label.TranslatePoint(new Point(), footer);
                        Assert.NotNull(labelOrigin);
                        Assert.True(labelOrigin.Value.X + label.Bounds.Width <= cancel.Bounds.Left);
                    }
                    Assert.True(cancel.Bounds.Right <= submit.Bounds.Left);
                    Assert.True(submit.Bounds.Right <= footer.Bounds.Width);
                    foreach (var button in new[] { cancel, submit })
                    {
                        Assert.Equal(HorizontalAlignment.Center, button.HorizontalContentAlignment);
                        Assert.Equal(VerticalAlignment.Center, button.VerticalContentAlignment);
                        var presenter = Assert.Single(button.GetVisualDescendants().OfType<ContentPresenter>());
                        var content = Assert.IsAssignableFrom<Control>(presenter.Child);
                        var origin = content.TranslatePoint(new Point(), button);
                        Assert.NotNull(origin);
                        Assert.InRange(Math.Abs(origin.Value.X + content.Bounds.Width / 2 - button.Bounds.Width / 2), 0, 1);
                        Assert.InRange(Math.Abs(origin.Value.Y + content.Bounds.Height / 2 - button.Bounds.Height / 2), 0, 1);
                    }
                    if (size.Height == 220)
                    {
                        var content = Assert.IsAssignableFrom<Control>(fields.Content);
                        content.Measure(new Size(fields.Bounds.Width, double.PositiveInfinity));
                        Assert.True(content.DesiredSize.Height > fields.Bounds.Height);
                        Assert.Equal(ScrollBarVisibility.Auto, fields.VerticalScrollBarVisibility);
                    }
                }

                var project = ComponentCreationTests.MakeProject();
                var existingComponent = new Component
                {
                    Namespace = "Game.Entities",
                    ClassName = "Actor",
                    BaseInheritedComponent = CoreComponent.EntityComponent()
                };
                existingComponent.CustomProperties.Add(new CustomProperty { Name = "Health", TypeName = typeof(int).FullName, DefaultValue = 10 });
                var editComponentDialog = (CreateComponentTypeDialog)Activator.CreateInstance(
                    typeof(CreateComponentTypeDialog), BindingFlags.Instance | BindingFlags.NonPublic, null,
                    new object[] { project, existingComponent, Array.Empty<Component>() }, null);
                Assert.Equal("Edit Component", editComponentDialog.Title);
                Assert.Equal("Actor", editComponentDialog.FindControl<TextBox>("ComponentName").Text);
                Assert.Equal("Game.Entities", editComponentDialog.FindControl<AutoCompleteBox>("ComponentNamespace").Text);
                Assert.True(editComponentDialog.FindControl<TextBlock>("EditWarning").IsVisible);
                Assert.False(editComponentDialog.FindControl<CheckBox>("RememberFields").IsVisible);
                Assert.Equal("_Save", editComponentDialog.FindControl<Button>("CreateButton").Content);
                Assert.Single(editComponentDialog.FindControl<ListBox>("CustomProperties").ItemsSource.Cast<object>());
                var entity2d = new Component
                {
                    Namespace = "Engine", ClassName = "Entity2d", BaseInheritedComponent = CoreComponent.EntityComponent()
                };
                var otherEntity2d = new Component
                {
                    Namespace = "Game", ClassName = "Entity2d", BaseInheritedComponent = CoreComponent.EntityComponent()
                };
                entity2d.CustomProperties.Add(new CustomProperty { Name = "Inherited", TypeName = typeof(int).FullName });
                var createDialog = new CreateComponentTypeDialog(project, null, CoreComponent.EntityComponent(),
                    new[] { entity2d, otherEntity2d }, new ComponentCreationSettingContext());
                var createRoot = (Grid)createDialog.Content;
                var rememberComponent = createDialog.FindControl<CheckBox>("RememberFields");
                Assert.True(rememberComponent.IsChecked);
                rememberComponent.IsChecked = false;
                Assert.Equal(false, createDialog.DataContext.GetType().GetProperty("RememberFields").GetValue(createDialog.DataContext));
                var componentFields = createDialog.FindControl<ScrollViewer>("ComponentFields");
                var creationFooter = createDialog.FindControl<Grid>("CreationFooter");
                var cancelComponent = createDialog.FindControl<Button>("CancelButton");
                var createButton = createDialog.FindControl<Button>("CreateButton");
                var nameField = createDialog.FindControl<TextBox>("ComponentName");
                var namespaceLabel = createDialog.FindControl<Label>("NamespaceLabel");
                var namespaceRow = createDialog.FindControl<Grid>("NamespaceRow");
                var namespaceError = createDialog.FindControl<TextBlock>("NamespaceError");
                var baseTypeLabel = createDialog.FindControl<Label>("BaseTypeLabel");
                Assert.False(namespaceError.IsVisible);
                var propertyList = createDialog.FindControl<ListBox>("CustomProperties");
                var editProperty = createDialog.FindControl<Button>("EditCustomProperty");
                var removeProperty = createDialog.FindControl<Button>("RemoveCustomProperty");
                var view = createDialog.DataContext;
                var draft = new CustomProperty { Name = "Health", TypeName = typeof(int).FullName, DefaultValue = 10 };
                view.GetType().GetMethod("AddProperty").Invoke(view, new object[] { draft, typeof(int), true });
                Assert.False(editProperty.IsEnabled);
                propertyList.SelectedItem = Assert.Single(propertyList.ItemsSource.Cast<object>());
                Assert.True(editProperty.IsEnabled);
                Assert.True(removeProperty.IsEnabled);
                foreach (var size in new[] { new Size(320, 280), new Size(560, 620) })
                {
                    createRoot.Measure(size);
                    createRoot.Arrange(new Rect(size));
                    Assert.True(componentFields.Bounds.Bottom <= creationFooter.Bounds.Top);
                    Assert.True(creationFooter.Bounds.Bottom <= createRoot.Bounds.Height);
                    Assert.True(rememberComponent.Bounds.Right <= cancelComponent.Bounds.Left);
                    Assert.True(rememberComponent.Bounds.Top < cancelComponent.Bounds.Bottom && cancelComponent.Bounds.Top < rememberComponent.Bounds.Bottom);
                    var label = Assert.IsType<AccessText>(rememberComponent.Content);
                    var labelOrigin = label.TranslatePoint(new Point(), creationFooter);
                    Assert.NotNull(labelOrigin);
                    Assert.True(labelOrigin.Value.X + label.Bounds.Width <= cancelComponent.Bounds.Left);
                    Assert.True(cancelComponent.Bounds.Right <= createButton.Bounds.Left);
                    Assert.True(createButton.Bounds.Right <= creationFooter.Bounds.Width);
                    var fieldsContent = Assert.IsAssignableFrom<Control>(componentFields.Content);
                    fieldsContent.Measure(new Size(componentFields.Bounds.Width, double.PositiveInfinity));
                    fieldsContent.Arrange(new Rect(0, 0, componentFields.Bounds.Width, fieldsContent.DesiredSize.Height));
                    Assert.Equal(namespaceLabel.Bounds.Top - nameField.Bounds.Bottom,
                        baseTypeLabel.Bounds.Top - namespaceRow.Bounds.Bottom, 3);
                    var scrollbar = Assert.Single(componentFields.GetVisualDescendants().OfType<ScrollBar>(),
                        bar => bar.Orientation == Orientation.Vertical &&
                            bar.GetVisualAncestors().OfType<ScrollViewer>().FirstOrDefault() == componentFields);
                    var scrollbarOrigin = scrollbar.TranslatePoint(new Point(), componentFields);
                    Assert.NotNull(scrollbarOrigin);
                    Assert.True(nameField.Bounds.Width > 0);
                    Assert.True(scrollbar.Bounds.Width > 0);
                    Assert.True(fieldsContent.Bounds.X + nameField.Bounds.Right + 4 <= scrollbarOrigin.Value.X);
                }
                namespaceError.DataContext = new { NamespaceSelectionError = "Choose a folder inside the project source folder." };
                Assert.True(namespaceError.IsVisible);
                Assert.Equal("Choose a folder inside the project source folder.", namespaceError.Text);
                namespaceError.ClearValue(Control.DataContextProperty);
                var selector = createDialog.FindControl<ComboBox>("RootType");
                var entityOptions = createDialog.FindControl<StackPanel>("EntityOptions");
                Assert.True(entityOptions.IsVisible);
                Assert.Collection(entityOptions.Children.OfType<CheckBox>(),
                    checkBox => Assert.True(checkBox.IsChecked),
                    checkBox => Assert.True(checkBox.IsChecked));
                createDialog.FindControl<TextBox>("ComponentName").Text = "Actor";
                Assert.Null(createDialog.FindControl<TextBlock>("ResultName"));
                createDialog.FindControl<AutoCompleteBox>("ComponentNamespace").Text = "Game.Characters";
                var baseBox = createDialog.FindControl<AutoCompleteBox>("ParentComponent");
                Assert.Contains(entity2d.FullName, baseBox.ItemsSource.Cast<string>());
                Assert.Equal(CoreComponent.EntityComponent().ClassName, baseBox.Text);
                baseBox.IsDropDownOpen = true;
                baseBox.SelectedItem = entity2d.FullName;
                Assert.Equal(entity2d.FullName, baseBox.Text);
                baseBox.IsDropDownOpen = false;
                Assert.Equal(entity2d.ClassName, baseBox.Text);
                Assert.Same(entity2d, createDialog.DataContext.GetType().GetProperty("ParentComponent").GetValue(createDialog.DataContext));
                var inheritedRow = propertyList.ItemsSource.Cast<object>().First();
                var propertyContent = Assert.IsType<StackPanel>(propertyList.ItemTemplate.Build(inheritedRow));
                propertyContent.DataContext = inheritedRow;
                var header = Assert.IsType<TextBlock>(propertyContent.Children[0]);
                Assert.Collection(header.Inlines.OfType<Run>(),
                    name => Assert.Equal("Inherited", name.Text),
                    inherited => Assert.Equal(" (inherited from Engine.Entity2d)", inherited.Text));
                Assert.DoesNotContain("inherited", Assert.IsType<TextBlock>(propertyContent.Children[1]).Text);
                propertyList.SelectedItem = inheritedRow;
                Assert.False(editProperty.IsEnabled);
                Assert.False(removeProperty.IsEnabled);
                baseBox.IsDropDownOpen = true;
                baseBox.SelectedItem = otherEntity2d.FullName;
                baseBox.IsDropDownOpen = false;
                Assert.Equal(otherEntity2d.ClassName, baseBox.Text);
                Assert.Same(otherEntity2d, createDialog.DataContext.GetType().GetProperty("ParentComponent").GetValue(createDialog.DataContext));
                var dialogModel = DispatchProxy.Create<IEditorDialogModel, ComponentCreationTests.CallbackProxy>();
                var chosenParent = new Component
                {
                    Namespace = "Game", ClassName = "Actor", BaseInheritedComponent = CoreComponent.EntityComponent()
                };
                ((ComponentCreationTests.CallbackProxy)dialogModel).Callback = (method, args) =>
                {
                    if (method.Name == nameof(IEditorDialogModel.SelectIconAsync))
                        return Task.FromResult("custom.png");
                    var filter = (FilterHelper)args[1];
                    Assert.False(filter.Filter(chosenParent.RootBaseComponent.FullName));
                    Assert.True(filter.Filter(chosenParent.RootBaseComponent.FullName + "Extra"));
                    Assert.True(filter.Filter(CoreComponent.SceneComponent().FullName));
                    return Task.FromResult(chosenParent);
                };
                ((ResourceProxy)resources).Dialogs = dialogModel;
                var creationViewModel = createDialog.DataContext;
                ((Task)creationViewModel.GetType().GetMethod("OpenComponents").Invoke(creationViewModel, null)).GetAwaiter().GetResult();
                Assert.Equal(chosenParent.ClassName, createDialog.FindControl<AutoCompleteBox>("ParentComponent").Text);
                ((Task)creationViewModel.GetType().GetMethod("OpenIcons").Invoke(creationViewModel, null)).GetAwaiter().GetResult();
                Assert.Equal("custom.png", creationViewModel.GetType().GetProperty("IconName").GetValue(creationViewModel));
                creationViewModel.GetType().GetMethod("InheritIcon").Invoke(creationViewModel, null);
                Assert.Null(creationViewModel.GetType().GetProperty("IconName").GetValue(creationViewModel));
                selector.SelectedIndex = 1;
                Assert.False(entityOptions.IsVisible);
                Assert.Equal(CoreComponent.SceneComponent().ClassName, createDialog.FindControl<AutoCompleteBox>("ParentComponent").Text);
                Assert.Equal("Game.Characters", createDialog.FindControl<AutoCompleteBox>("ComponentNamespace").Text);
                if (existing == null)
                {
                    submit.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    var error = dialog.FindControl<TextBlock>("validationError");
                    Assert.True(error.IsVisible);
                    Assert.Contains("Enter a property name", error.Text);
                }
            }
        }
        finally
        {
            resourceProperty.SetValue(null, previousResources);
            Application.Current.Styles.Remove(theme);
        }
    }

    [Fact]
    public void SharedMoveRules_PreserveCoreComponentChildFilters()
    {
        var parent = CoreComponent.SceneComponent();
        var node = CoreComponent.EntityComponent();
        var sibling = CoreComponent.EntityComponent();
        typeof(Component).GetProperty(nameof(Component.ParentComponent)).SetValue(node, parent);
        typeof(Component).GetProperty(nameof(Component.ParentComponent)).SetValue(sibling, parent);
        parent.Children.AddRange(new[] { node, sibling });

        Assert.True(TypeD.Models.ComponentMoveRules.TryResolve(node, sibling, MovePosition.After, out var destination, out var index));
        Assert.Same(parent, destination);
        Assert.Equal(1, index);
        Assert.True(TypeDCore.Commands.ComponentMoveCommand.TryResolve(node, sibling, MovePosition.After, out var commandDestination, out var commandIndex));
        Assert.Same(destination, commandDestination);
        Assert.Equal(index, commandIndex);
    }

    [Theory]
    [InlineData(true, 70, 160)]
    [InlineData(false, 88, 177)]
    public void ClipboardPosition_UsesViewerOriginOrAncestorPositions(bool targetFound, double expectedX, double expectedY)
    {
        var ancestor = new Component();
        ancestor.Properties.Add(new Property { Name = "Position", Type = typeof(Vec2), Value = new Vec2(2, 3) });
        var parent = new Component();
        parent.Properties.Add(new Property { Name = "Position", Type = typeof(Vec2), Value = new Vec2(10, 20) });
        typeof(Component).GetProperty(nameof(Component.ParentComponent)).SetValue(parent, ancestor);
        var node = new Component();
        node.Properties.Add(new Property { Name = "Position", Type = typeof(Vec2), Value = Vec2.Zero });
        var hooks = (IHookModel)Activator.CreateInstance(typeof(TypeDInit).Assembly.GetType("TypeD.Models.HookModel", throwOnError: true), nonPublic: true);
        hooks.AddHook<ViewerHitTestHook>(hook =>
        {
            Assert.Same(parent, hook.Target);
            hook.TargetFound = targetFound;
            hook.OriginX = 30;
            hook.OriginY = 40;
        });
        var initializerType = typeof(CoreComponent).Assembly.GetType("TypeDCore.TypeDCoreInitializer", throwOnError: true);
        var initializer = (TypeDModuleInitializer)Activator.CreateInstance(initializerType, nonPublic: true);
        typeof(TypeDModuleInitializer).GetProperty(nameof(TypeDModuleInitializer.Hooks)).SetValue(initializer, hooks);

        initializerType.GetMethod("PositionPastedNode", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(initializer,
            new object[] { new NodeClipboardPositionHook { Parent = parent, Node = node, X = 100, Y = 200 } });

        Assert.Equal(new Vec2(expectedX, expectedY), node.Properties[0].Value);
    }

    // The only place that reads how the root type is exposed, switch it when the API changes.
    private static string? RootType(Component component) => component.RootBaseComponent?.FullName;

    public static IEnumerable<object[]> BaseDefinitions()
    {
        yield return new object[] { "Entity", (Func<Component>)CoreComponent.EntityComponent, EntityName };
        yield return new object[] { "Drawable", (Func<Component>)CoreComponent.DrawableComponent, DrawableName };
        yield return new object[] { "Scene", (Func<Component>)CoreComponent.SceneComponent, SceneName };
        yield return new object[] { "Game", (Func<Component>)CoreComponent.GameComponent, GameName };
    }

    [Theory]
    [MemberData(nameof(BaseDefinitions))]
    public void BaseDefinition_HasExpectedRootType(string _, Func<Component> create, string expected)
    {
        Assert.Equal(expected, RootType(create()));
    }

    [Fact]
    public void DerivedComponent_HasRootTypeOfItsBase()
    {
        var entity = CoreComponent.EntityComponent();
        var player = Derive("Player", entity);
        var boss = Derive("Boss", player);

        Assert.Equal(EntityName, RootType(player));
        Assert.Equal(EntityName, RootType(boss));
    }

    [Fact]
    public void ComponentWithoutBase_HasNoMatchingRootType()
    {
        var component = new Component { ClassName = "Loose", Namespace = "Game" };

        Assert.NotEqual(EntityName, RootType(component));
        Assert.NotEqual(DrawableName, RootType(component));
    }

    [Theory]
    [InlineData("Entity", true, true)]
    [InlineData("Scene", true, true)]
    [InlineData("Drawable", false, false)]
    public void ChildFilter_AcceptsExpectedRootTypes(string parentName, bool acceptsEntity, bool acceptsDrawable)
    {
        var parent = (Func<Component>)BaseDefinitions().First(d => (string)d[0] == parentName)[1];
        var filter = new FilterHelper();
        parent().Template.ChildrenFilter(filter);

        Assert.Equal(acceptsEntity, filter.Filters.Contains($"{EntityName};"));
        Assert.Equal(acceptsDrawable, filter.Filters.Contains($"{DrawableName};"));
    }

    [Fact]
    public void ChildFilter_DecidesByRootTypeOfDerivedChildren()
    {
        var parent = CoreComponent.EntityComponent();
        var filter = new FilterHelper();
        parent.Template.ChildrenFilter(filter);

        var derivedEntity = Derive("Player", CoreComponent.EntityComponent());
        var derivedDrawable = Derive("Sprite", CoreComponent.DrawableComponent());
        var derivedScene = Derive("Level", CoreComponent.SceneComponent());

        Assert.Contains($"{RootType(derivedEntity)};", filter.Filters);
        Assert.Contains($"{RootType(derivedDrawable)};", filter.Filters);
        Assert.DoesNotContain($"{RootType(derivedScene)};", filter.Filters);
    }

    [Fact]
    public void EntityCode_WithoutBaseComponent_InheritsFromEngineType()
    {
        var component = CoreComponent.EntityComponent();
        var code = new EntityCode(component);

        Assert.Equal(EntityName, code.BaseClass);
        Assert.True(code.IsBaseComponentType);
    }

    [Fact]
    public void EntityCode_WithBaseComponent_InheritsFromBaseComponent()
    {
        var component = Derive("Player", CoreComponent.EntityComponent());
        var code = new EntityCode(component);

        Assert.Equal(EntityName, code.BaseClass);
        Assert.True(code.IsBaseComponentType);

        var nested = Derive("Boss", component);
        var nestedCode = new EntityCode(nested);

        Assert.Equal("Game.Player", nestedCode.BaseClass);
        Assert.False(nestedCode.IsBaseComponentType);
    }

    [Fact]
    public void DrawableCode_WithoutBaseComponent_InheritsFromEngineType()
    {
        var code = new DrawableCode(CoreComponent.DrawableComponent());

        Assert.Equal(DrawableName, code.BaseClass);
        Assert.True(code.IsBaseComponentType);
    }

    [Fact]
    public void ChildProperties_UsePublicOrProtectedVisibilityAndAreInitialized()
    {
        var parent = Derive("Level", CoreComponent.SceneComponent());
        var publicEntity = Child("Weapon", CoreComponent.EntityComponent(), true);
        var publicDrawable = Child("Sprite", CoreComponent.DrawableComponent(), true);
        var protectedDrawable = Child("Shadow", CoreComponent.DrawableComponent(), false);
        protectedDrawable.Properties.Add(new Property { Name = "Hidden", Type = typeof(bool), Value = true });
        var protectedLogic = Child("Movement", CoreComponent.LogicComponent(), false);
        var publicScene = Child("Level", CoreComponent.SceneComponent(), true);
        parent.Children.AddRange(new[] { publicEntity, publicDrawable, protectedDrawable, protectedLogic, publicScene });

        var output = GenerateSceneCode(parent);

        Assert.Contains("public Game.Weapon Weapon", output);
        Assert.Contains("public Game.Sprite Sprite", output);
        Assert.Contains("protected Game.Shadow Shadow", output);
        Assert.Contains("protected Game.Movement Movement", output);
        Assert.Matches(@"protected Game\.Shadow Shadow\s*\{\s*get;\s*private set;\s*\}", output);
        Assert.Contains("this.Shadow = this.Drawables.Create<Game.Shadow>", output);
        Assert.Contains("this.Shadow.Hidden = true;", output);
        Assert.Contains("this.Movement = this.Logics.Create<Game.Movement>", output);
        Assert.DoesNotContain("var child2 =", output);
        Assert.DoesNotContain("var child3 =", output);
        Assert.DoesNotContain("public Game.Level Level", output);
    }

    [Fact]
    public void ChildProperties_IncludeAddedNestedChildrenButNotDefinitionChildren()
    {
        var parent = Derive("Level", CoreComponent.SceneComponent());
        var enemy = Child("Enemy", CoreComponent.EntityComponent(), true);
        var enemySprite = Child("EnemySprite", CoreComponent.DrawableComponent(), false);
        var enemyData = Child("EnemyData", CoreComponent.EntityDataComponent(), false);
        var inherited = Child("Inherited", CoreComponent.DrawableComponent(), false);
        enemy.Children.AddRange(new[] { enemySprite, enemyData, inherited });
        enemy.DefinitionChildren.Add(inherited);
        parent.Children.Add(enemy);

        var output = GenerateSceneCode(parent);

        Assert.Contains("public Game.Enemy Enemy", output);
        Assert.Contains("protected Game.EnemySprite EnemySprite", output);
        Assert.Contains("this.EnemySprite = this.Enemy.Drawables.Create<Game.EnemySprite>", output);
        Assert.Contains("protected Game.EnemyData EnemyData", output);
        Assert.Contains("this.EnemyData = this.Enemy.CreateData<Game.EnemyData>", output);
        Assert.DoesNotContain("Game.Inherited Inherited", output);
    }

    [Fact]
    public void ChildProperties_DirectEntityDataUsesProtectedLookupAndStableUniqueNames()
    {
        var entity = Derive("Player", CoreComponent.EntityComponent());
        var data = Child("Stats", CoreComponent.EntityDataComponent(), false);
        data.Properties.Add(new Property { Name = "ID", Value = "stats", ReadOnly = true });
        data.Properties.Add(new Property { Name = "Health", Type = typeof(int), Value = 50 });
        var first = Child("Sprite", CoreComponent.DrawableComponent(), false);
        var second = Child("Sprite", CoreComponent.DrawableComponent(), true);
        entity.Children.AddRange(new[] { data, first, second });
        var code = new TestEntityCode(entity);
        code.GenerateEntity();

        Assert.Contains("protected Game.Stats Stats", code.Output);
        Assert.Contains("get => GetData<Game.Stats>();", code.Output);
        Assert.Contains("protected Game.Sprite Sprite", code.Output);
        Assert.Contains("public Game.Sprite Sprite2", code.Output);
        Assert.Contains("this.CreateData<Game.Stats>(\"stats\");", code.Output);
        Assert.Contains("this.Stats.Health = 50;", code.Output);
        Assert.Contains("this.Sprite = this.Drawables.Create<Game.Sprite>", code.Output);
        Assert.Contains("this.Sprite2 = this.Drawables.Create<Game.Sprite>", code.Output);
        Assert.DoesNotContain("var child", code.Output);
    }

    [Fact]
    public void ChildProperties_UseThisQualifierWhenNameMatchesALocal()
    {
        var scene = Derive("Level", CoreComponent.SceneComponent());
        var parent = Child("Actor", CoreComponent.EntityComponent(), false);
        var inherited = Child("Inherited", CoreComponent.EntityComponent(), false);
        inherited.Properties.Add(new Property { Name = "Pause", Type = typeof(bool), Value = true });
        var added = Child("child1", CoreComponent.DrawableComponent(), false);
        inherited.Children.Add(added);
        parent.Children.Add(inherited);
        parent.DefinitionChildren.Add(inherited);
        scene.Children.Add(parent);

        var output = GenerateSceneCode(scene);

        Assert.Contains("var child1 = this.Actor.Entities.GetEntityByID", output);
        Assert.Contains("this.child1 = child1.Drawables.Create<Game.child1>", output);
    }

    [Fact]
    public void ChildProperties_UseTypeLookupForDataWithEmptyId()
    {
        var entity = Derive("Player", CoreComponent.EntityComponent());
        var data = Child("Stats", CoreComponent.EntityDataComponent(), false);
        data.Properties.Add(new Property { Name = "Health", Type = typeof(int), Value = 50 });
        entity.Children.Add(data);
        var code = new TestEntityCode(entity);
        code.GenerateEntity();

        Assert.Contains("this.CreateData<Game.Stats>(\"\");", code.Output);
        Assert.Contains("this.Stats.Health = 50;", code.Output);
    }

    [Fact]
    public void EntityDataChildren_AreLimitedToOnePerExactTypeIncludingInheritedChildren()
    {
        var root = CoreComponent.EntityDataComponent();
        var baseEntity = Derive("Base", CoreComponent.EntityComponent());
        var inherited = Child("Stats", root, false);
        inherited.Template = new EntityDataComponentTemplate();
        baseEntity.Children.Add(inherited);
        var entity = Derive("Actor", baseEntity);
        entity.Template = new EntityComponentTemplate();
        typeof(TypeD.Components.ComponentTemplate).GetProperty(nameof(TypeD.Components.ComponentTemplate.Component))
            .SetValue(entity.Template, entity);
        var duplicate = Child("Stats", root, false);
        duplicate.Template = new EntityDataComponentTemplate();
        var other = Child("OtherStats", root, false);
        other.Template = new EntityDataComponentTemplate();

        Assert.False(entity.Template.CanAddChild(duplicate));
        Assert.True(entity.Template.CanAddChild(other));
        inherited.Removed = true;
        Assert.True(entity.Template.CanAddChild(duplicate));
    }

    [Fact]
    public void EntityDataChildren_AreAllowedOnEntitiesAndGenerateInstanceOverrides()
    {
        var entity = CoreComponent.EntityComponent();
        var scene = CoreComponent.SceneComponent();
        var entityFilter = new FilterHelper();
        var sceneFilter = new FilterHelper();
        entity.Template.ChildrenFilter(entityFilter);
        scene.Template.ChildrenFilter(sceneFilter);
        var dataRoot = CoreComponent.EntityDataComponent();
        Assert.Contains(dataRoot.FullName + ";", entityFilter.Filters);
        Assert.DoesNotContain(dataRoot.FullName + ";", sceneFilter.Filters);

        var actor = Child("Actor", entity, false);
        actor.Properties.Add(new Property { Name = "ID", Value = "actor", ReadOnly = true });
        var data = Child("Stats", dataRoot, true);
        data.Properties.Add(new Property { Name = "ID", Value = "stats", ReadOnly = true });
        data.Properties.Add(new Property { Name = "Health", Type = typeof(int), Value = 50 });
        data.OveriddenProperties.Add(new Property { Name = "Health", Type = typeof(int), Value = 10 });
        var metadata = new ExtractPropertiesHook(data);
        typeof(CoreComponent).Assembly.GetType("TypeDCore.Models.EntityDataTemplateModel", true)
            .GetMethod("AddEditorProperty", BindingFlags.Static | BindingFlags.NonPublic)
            .Invoke(null, new object[] { metadata });
        data.Properties.AddRange(metadata.Properties);
        metadata.Properties.Single().Value = "template-id";
        actor.Children.Add(data);
        actor.DefinitionChildren.Add(data);
        scene.Children.Add(actor);
        var generated = GenerateSceneCode(scene);
        Assert.Contains("GetData<Game.Stats>()", generated);
        Assert.Contains(".Health = 50;", generated);
        Assert.DoesNotContain("$TypeD.EntityDataTemplate", generated);
        Assert.True(data.IsPropertyReadOnly(data.Properties.Single(property => property.Name == "Health")));
        Assert.DoesNotContain("CreateData<Game.Stats>", generated);

        data.Removed = true;
        generated = GenerateSceneCode(scene);
        Assert.Contains(".DestroyData(", generated);
        Assert.DoesNotContain(".Health = 50;", generated);
    }

    [Fact]
    public void GameTemplate_AllowsAtMostOneChildPerSceneType()
    {
        var game = CoreComponent.GameComponent();
        var level = Child("Level", CoreComponent.SceneComponent(), false);
        var menu = Child("Menu", CoreComponent.SceneComponent(), false);
        var template = game.Template;
        typeof(TypeD.Components.ComponentTemplate).GetProperty(nameof(TypeD.Components.ComponentTemplate.Component)).SetValue(template, game);
        Assert.True(template.CanAddChild(level));
        game.Children.Add(level);

        Assert.False(template.CanAddChild(level));
        Assert.True(template.CanAddChild(menu));

        level.Removed = true;
        Assert.True(template.CanAddChild(level));
    }

    [Fact]
    public void DrawableComponent_CannotHaveChildren()
    {
        var drawable = CoreComponent.DrawableComponent();
        var drawableChild = Child("Sprite", CoreComponent.DrawableComponent(), false);
        var derivedDrawable = Derive("AnimatedSprite", CoreComponent.DrawableComponent());
        var entityChild = Child("ChildEntity", CoreComponent.EntityComponent(), false);
        var filter = new FilterHelper();

        drawable.Template.ChildrenFilter(filter);

        Assert.False(drawable.Template.CanHaveChildren);
        Assert.True(filter.ExcludeAll);
        Assert.False(drawable.Template.CanAddChild(drawableChild));
        Assert.False(drawable.Template.CanAddChild(derivedDrawable));
        Assert.False(drawable.Template.CanAddChild(entityChild));
        Assert.True(filter.Filter(drawableChild.RootBaseComponent.FullName));
        Assert.True(filter.Filter(entityChild.RootBaseComponent.FullName));
        Assert.True(new FilterHelperProbe(CoreComponent.EntityComponent()).Accepts(drawableChild));
        Assert.True(CoreComponent.EntityComponent().Template.CanHaveChildren);
    }

    [Fact]
    public void LegacyDrawableTemplateName_UpgradesToGenericTemplate()
    {
        var initializerType = typeof(CoreComponent).Assembly.GetType("TypeDCore.TypeDCoreInitializer", true);
        var initializer = (TypeDModuleInitializer)Activator.CreateInstance(initializerType);
        var formatsType = typeof(Component).Assembly.GetType("TypeD.Models.FormatVersionModel", true);
        var formats = (IFormatVersionModel)Activator.CreateInstance(formatsType);
        using var registration = formats.Register("TypeOCore", Assert.Single(initializer.FormatVersions));
        var document = System.Text.Json.Nodes.JsonNode.Parse(
            """{"TemplateClass":"TypeDCore.Components.DrawableComponentTemplate"}""").AsObject();

        var upgraded = formats.Upgrade(document, FormatDocumentKind.Component);

        Assert.Equal(CoreComponent.DrawableComponent().Template.GetType().FullName, upgraded["TemplateClass"].GetValue<string>());
        Assert.Equal(1, upgraded["FormatVersions"]["TypeOCore"].GetValue<int>());
    }

    [Fact]
    public void GameCode_SetsContentPathBeforeGameAndSceneInitialization()
    {
        var game = Derive("MyGame", CoreComponent.GameComponent());
        var scene = Child("Level", CoreComponent.SceneComponent(), false);
        game.Children.Add(scene);

        var output = GenerateGameCode(game, scene);
        var baseInitialize = output.IndexOf("base.Initialize();", StringComparison.Ordinal);
        var contentPath = output.IndexOf("ContentLoader.BasePath = System.IO.Path.Combine(System.AppContext.BaseDirectory, \"content\");", StringComparison.Ordinal);
        Assert.True(baseInitialize >= 0 && contentPath > baseInitialize);
        Assert.True(contentPath < output.IndexOf("InternalInitialize();", StringComparison.Ordinal));
        Assert.True(contentPath < output.IndexOf("Scenes.CreateScene<", StringComparison.Ordinal));
    }

    [Fact]
    public void GameCode_CreatesSceneChildrenAndAppliesOnlyPropertyOverrides()
    {
        var game = Derive("MyGame", CoreComponent.GameComponent());
        var first = Child("Level", CoreComponent.SceneComponent(), false);
        first.Namespace = "Game.Levels";
        first.Properties.Add(new Property { Name = "Pause", Type = typeof(bool), Value = true });
        first.Properties.Add(new Property { Name = "Hide", Type = typeof(bool), Value = false });
        first.OveriddenProperties.Add(new Property { Name = "Hide", Value = false });
        first.Properties.Add(new Property { Name = "ReadOnly", Type = typeof(int), Value = 1, ReadOnly = true });
        var second = Child("Menu", CoreComponent.SceneComponent(), false);
        second.Properties.Add(new Property { Name = "Hide", Type = typeof(bool), Value = true });
        var removed = Child("Removed", CoreComponent.SceneComponent(), false);
        removed.Removed = true;
        game.Children.AddRange(new[] { first, Child("Other", CoreComponent.GameComponent(), false), removed, second });

        var output = GenerateGameCode(game, second);

        Assert.Contains("var scene = Scenes.CreateScene<Game.Levels.Level>();", output);
        Assert.Contains("scene.Pause = true;", output);
        Assert.Contains("var scene = Scenes.CreateScene<Game.Menu>();", output);
        Assert.Contains("scene.Hide = true;", output);
        Assert.DoesNotContain("scene.Hide = false;", output);
        Assert.DoesNotContain("scene.ReadOnly =", output);
        Assert.DoesNotContain("Game.Removed>", output);
        Assert.DoesNotContain("Game.Other>", output);
        Assert.True(output.IndexOf("InternalInitialize();", StringComparison.Ordinal) < output.IndexOf("CreateScene<Game.Levels.Level>", StringComparison.Ordinal));
    }

    [Fact]
    public void GameCode_SetsTheStartingSceneAfterAllScenesAreCreated()
    {
        var game = Derive("MyGame", CoreComponent.GameComponent());
        var first = Child("Level", CoreComponent.SceneComponent(), false);
        var second = Child("Menu", CoreComponent.SceneComponent(), false);
        game.Children.AddRange(new[] { first, second });

        var output = GenerateGameCode(game, first);

        Assert.Equal(1, Regex.Matches(output, "Scenes.SetScene<").Count);
        Assert.Contains("Scenes.SetScene<Game.Level>();", output);
        Assert.True(output.IndexOf("CreateScene<Game.Menu>", StringComparison.Ordinal) < output.IndexOf("Scenes.SetScene<Game.Level>", StringComparison.Ordinal));
        Assert.DoesNotContain("StartingScene =", output);
    }

    [Fact]
    public void GameCode_DoesNotSetASceneWhenTheStartingSceneIsMissing()
    {
        var game = Derive("MyGame", CoreComponent.GameComponent());
        var scene = Child("Level", CoreComponent.SceneComponent(), false);
        var other = Child("Other", CoreComponent.SceneComponent(), false);
        game.Children.Add(scene);

        Assert.DoesNotContain("Scenes.SetScene<", GenerateGameCode(game, other));
        scene.Removed = true;
        Assert.DoesNotContain("Scenes.SetScene<", GenerateGameCode(game, scene));
        Assert.Equal(new string[0], StartingScene.Options(game));
    }

    [Fact]
    public void StartingSceneProperty_OffersTheScenesOfTheGame()
    {
        var game = Derive("MyGame", CoreComponent.GameComponent());
        game.Children.AddRange(new[] { Child("Level", CoreComponent.SceneComponent(), false), Child("Player", CoreComponent.EntityComponent(), false) });
        var property = Property.CreateDynamicComboBox(StartingScene.PropertyName, StartingScene.Options);

        Assert.Equal(new[] { "Game.Level" }, property.DynamicOptions(game));
        Assert.False(property.GenerateCode);
        Assert.Same(property.DynamicOptions, new Property(property).DynamicOptions);
    }

    [Fact]
    public void GameCode_WithoutWindows_AddsNoWindowCode()
    {
        var game = Derive("MyGame", CoreComponent.GameComponent());
        var scene = Child("Level", CoreComponent.SceneComponent(), false);
        game.Children.Add(scene);

        var output = GenerateGameCode(game, scene);

        Assert.DoesNotContain("WindowService", output);
        Assert.DoesNotContain("MainWindow", output);
    }

    [Fact]
    public void GameCode_FirstWindowIsMainWindowAndOnlyAWindowService()
    {
        var game = Derive("MyGame", CoreComponent.GameComponent());
        var scene = Child("Level", CoreComponent.SceneComponent(), false);
        game.Children.AddRange(new[] { scene, WindowChild("Main \"Window\"", 10, 20, 800, 600) });

        var output = GenerateGameCode(game, scene);

        Assert.Contains("[TypeOEngine.Typedeaf.Core.Attributes.TypeOInject]", output);
        Assert.Contains("public TypeOEngine.Typedeaf.Desktop.Engine.Services.WindowService WindowService { get; set; }", output);
        Assert.Contains("MainWindow = WindowService.CreateWindow(\"Main \\\"Window\\\"\", new TypeOEngine.Typedeaf.Core.Common.Vec2i(10, 20), new TypeOEngine.Typedeaf.Core.Common.Vec2i(800, 600));", output);
        Assert.DoesNotContain("Windows", output);
        Assert.True(output.IndexOf("MainWindow =", StringComparison.Ordinal) < output.IndexOf("CreateScene<", StringComparison.Ordinal));
    }

    [Fact]
    public void GameCode_AdditionalWindowsAreAddedToAList()
    {
        var game = Derive("MyGame", CoreComponent.GameComponent());
        var scene = Child("Level", CoreComponent.SceneComponent(), false);
        var removed = WindowChild("Removed", 0, 0, 1, 1);
        removed.Removed = true;
        game.Children.AddRange(new[] { scene, WindowChild("A", 0, 0, 1, 1), removed, WindowChild("B", 1, 2, 3, 4), WindowChild("C", 5, 6, 7, 8) });

        var output = GenerateGameCode(game, scene);

        Assert.Contains("List<TypeOEngine.Typedeaf.Core.Engine.Graphics.Interfaces.IWindow> Windows", output);
        Assert.Equal(1, Regex.Matches(output, "MainWindow =").Count);
        Assert.Contains("Windows.Add(WindowService.CreateWindow(\"B\"", output);
        Assert.Contains("Windows.Add(WindowService.CreateWindow(\"C\"", output);
        Assert.DoesNotContain("Removed", output);
    }

    [Fact]
    public void WindowComponent_CanOnlyBeAddedToAGame()
    {
        var window = CoreComponent.WindowComponent();
        Assert.Equal(WindowName, RootType(window));
        Assert.False(new FilterHelperProbe(CoreComponent.EntityComponent()).Accepts(window));
        Assert.False(new FilterHelperProbe(CoreComponent.SceneComponent()).Accepts(window));
        Assert.False(new FilterHelperProbe(CoreComponent.DrawableComponent()).Accepts(window));
        Assert.False(new FilterHelperProbe(window).Accepts(CoreComponent.EntityComponent()));
        Assert.True(new FilterHelperProbe(CoreComponent.GameComponent()).Accepts(window));
        Assert.False(window.Template.CanHaveChildren);
        Assert.False(window.Template.CanAddChild(CoreComponent.EntityComponent()));
    }

    [Fact]
    public void GameCode_InitializesActiveServicesBeforeUserCode()
    {
        var game = Derive("MyGame", CoreComponent.GameComponent());
        var scene = Child("Level", CoreComponent.SceneComponent(), false);
        var service = new Component { ClassName = "TestService", Namespace = "Test", Template = new TestServiceTemplate() };
        var otherService = new Component { ClassName = "OtherService", Namespace = "Test", Template = new TestServiceTemplate() };
        var removed = new Component { ClassName = "RemovedService", Namespace = "Test", Template = new TestServiceTemplate(), Removed = true };
        game.Children.AddRange(new[] { scene, service, removed, otherService });

        var output = GenerateGameCode(game, scene);

        Assert.Contains("private Test.TestService TestService { get; set; }", output);
        Assert.Contains("private Test.OtherService OtherService { get; set; }", output);
        Assert.Contains("TestService.ConfigureTestService();", output);
        Assert.Contains("OtherService.ConfigureTestService();", output);
        Assert.DoesNotContain("RemovedService", output);
        Assert.DoesNotContain("__typeDServiceContext", output);
        Assert.Equal(2, Regex.Matches(output, "ConfigureTestService").Count);
        Assert.True(output.IndexOf("ConfigureTestService", StringComparison.Ordinal) < output.IndexOf("InternalInitialize();", StringComparison.Ordinal));
    }

    [Fact]
    public void GameCode_RejectsInheritedDuplicateServiceConfiguration()
    {
        var baseGame = Derive("BaseGame", CoreComponent.GameComponent());
        var service = new Component { ClassName = "TestService", Namespace = "Test", Template = new TestServiceTemplate() };
        baseGame.Children.Add(service);
        var game = Derive("MyGame", baseGame);
        game.Children.Add(new Component { ClassName = "TestService", Namespace = "Test", Template = new TestServiceTemplate() });
        var scene = Child("Level", CoreComponent.SceneComponent(), false);
        var error = Assert.Throws<InvalidOperationException>(() => GenerateGameCode(game, scene));
        Assert.Contains("more than one configuration", error.Message);
    }

    private sealed class TestServiceTemplate : TypeD.Components.ComponentTemplate<TypeDCore.Code.Window.WindowCode>, IGameServiceTemplate
    {
        public override void ChildrenFilter(FilterHelper filter) => filter.ExcludeAll = true;
        public IEnumerable<string> GetInitializationCode(Component component, string serviceExpression)
        {
            yield return $"{serviceExpression}.ConfigureTestService();";
        }
    }

    [Fact]
    public void DrawStackComponent_CanOnlyBeAddedToASceneAndHoldsEntitiesAndDrawables()
    {
        var stack = CoreComponent.DrawStackComponent();
        Assert.Equal(DrawStackName, RootType(stack));
        Assert.True(new FilterHelperProbe(CoreComponent.SceneComponent()).Accepts(stack));
        Assert.False(new FilterHelperProbe(CoreComponent.GameComponent()).Accepts(stack));
        Assert.False(new FilterHelperProbe(CoreComponent.EntityComponent()).Accepts(stack));
        Assert.False(new FilterHelperProbe(CoreComponent.WindowComponent()).Accepts(stack));
        Assert.False(new FilterHelperProbe(stack).Accepts(stack));
        Assert.True(new FilterHelperProbe(stack).Accepts(CoreComponent.EntityComponent()));
        Assert.True(new FilterHelperProbe(stack).Accepts(CoreComponent.DrawableComponent()));
        Assert.False(new FilterHelperProbe(stack).Accepts(CoreComponent.SceneComponent()));
    }

    [Fact]
    public void SceneCode_DrawStackChildrenCreateTheirChildrenUnderTheStack()
    {
        var scene = Derive("Level", CoreComponent.SceneComponent());
        var rootEntity = Child("Root", CoreComponent.EntityComponent(), false);
        var stack = Child("Hud", CoreComponent.DrawStackComponent(), false);
        stack.Properties.Add(new Property { Name = "Name", Type = typeof(string), Value = "Hud" });
        stack.Properties.Add(new Property { Name = "DrawOrder", Type = typeof(int), Value = 5 });
        stack.Properties.Add(new Property { Name = "IgnoreCamera", Type = typeof(bool), Value = true });
        var stackEntity = Child("Button", CoreComponent.EntityComponent(), true);
        var stackDrawable = Child("Label", CoreComponent.DrawableComponent(), false);
        stack.Children.AddRange(new[] { stackEntity, stackDrawable });
        scene.Children.AddRange(new[] { rootEntity, stack });

        var output = GenerateSceneCode(scene);

        Assert.Contains("DrawAllStacks(Canvas);", output);
        Assert.Contains("this.CreateDrawStack(\"", output);
        Assert.Contains("\", \"Hud\", 5, true);", output);
        Assert.Contains("Entities.Create<Game.Button>(", output);
        Assert.Contains(", drawStack: child1);", output);
        Assert.Contains("child1.DrawableManager.Create<Game.Label>(", output);
        Assert.Contains("public Game.Button Button", output);
        Assert.DoesNotContain("Entities.Create<Game.Root>(\"" + rootEntity.ID + "\", drawStack", output);
    }

    private sealed class FilterHelperProbe(Component parent)
    {
        public bool Accepts(Component child)
        {
            var filter = new FilterHelper();
            parent.Template.ChildrenFilter(filter);
            return filter.Filters.Contains($"{child.RootBaseComponent.FullName};");
        }
    }

    private static string GenerateSceneCode(Component scene)
    {
        var code = new TestSceneCode(scene);
        code.GenerateScene();
        return code.Output;
    }

    private sealed class TestSceneCode(Component component) : TypeDCore.Code.Scene.SceneCode(component)
    {
        public string Output => TypeDFile.Output.ToString();

        public void GenerateScene()
        {
            TypeDFile.AutoGeneratedFile = false;
            Writer.TargetFile = TypeDFile;
            InitTypeDClass();
            Generate();
        }
    }

    private static Component WindowChild(string title, int x, int y, int width, int height)
    {
        var window = Child("Window", CoreComponent.WindowComponent(), false);
        window.Properties.Add(new Property { Name = "Title", Type = typeof(string), Value = title });
        window.Properties.Add(new Property { Name = "Position", Type = typeof(Vec2i), Value = new Vec2i(x, y) });
        window.Properties.Add(new Property { Name = "Size", Type = typeof(Vec2i), Value = new Vec2i(width, height) });
        return window;
    }

    private static string GenerateGameCode(Component game, Component startScene)
    {
        game.Properties.Add(Property.CreateDynamicComboBox(StartingScene.PropertyName, StartingScene.Options));
        game.Properties[^1].Value = startScene.FullName;
        var provider = DispatchProxy.Create<IComponentProvider, SceneProviderProxy>();
        var resources = DispatchProxy.Create<IResourceModel, ResourceProxy>();
        ((ResourceProxy)resources).Provider = provider;
        var project = (Project)RuntimeHelpers.GetUninitializedObject(typeof(Project));
        var code = new TestGameCode(game);
        typeof(Codalyzer).GetProperty(nameof(Codalyzer.Resources)).SetValue(code, resources);
        typeof(Codalyzer).GetProperty(nameof(Codalyzer.Project)).SetValue(code, project);
        code.GenerateGame();
        return code.Output;
    }

    public class SceneProviderProxy : DispatchProxy
    {
        protected override object Invoke(MethodInfo targetMethod, object[] args)
        {
            throw new NotSupportedException(targetMethod.Name);
        }
    }

    public class ResourceProxy : DispatchProxy
    {
        public IComponentProvider Provider { get; set; }
        public IUINotifyModel UINotify { get; set; }
        public IEditorDialogModel Dialogs { get; set; }

        protected override object Invoke(MethodInfo targetMethod, object[] args)
        {
            if (targetMethod.Name == nameof(IResourceModel.Get))
            {
                var type = targetMethod.GetGenericArguments()[0];
                if (type == typeof(IComponentProvider)) return Provider;
                if (type == typeof(IUINotifyModel)) return UINotify;
                if (type == typeof(IEditorDialogModel)) return Dialogs;
                return null;
            }
            throw new NotSupportedException(targetMethod.Name);
        }
    }

    private sealed class TestGameCode(Component component) : GameCode(component)
    {
        public string Output => TypeDFile.Output.ToString();

        public void GenerateGame()
        {
            TypeDFile.AutoGeneratedFile = false;
            Writer.TargetFile = TypeDFile;
            InitTypeDClass();
            Generate();
        }
    }

    private static Component Derive(string name, Component baseComponent)
    {
        return new Component
        {
            ClassName = name,
            Namespace = "Game",
            BaseInheritedComponent = baseComponent
        };
    }

    private static Component Child(string name, Component baseComponent, bool isPublic)
    {
        var child = Derive(name, baseComponent);
        child.Public = isPublic;
        return child;
    }

    private sealed class TestEntityCode(Component component) : EntityCode(component)
    {
        public string Output => TypeDFile.Output.ToString();

        public void GenerateEntity()
        {
            TypeDFile.AutoGeneratedFile = false;
            Writer.TargetFile = TypeDFile;
            InitTypeDClass();
            Generate();
        }
    }
}
