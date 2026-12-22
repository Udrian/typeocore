using System.Reflection;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using TypeD.Commands;
using TypeD.Models.Data;
using TypeD.Models.Data.Hooks;
using TypeD.Models.Data.SaveContexts;
using TypeD.Models.Data.SettingContexts;
using TypeD.Models.Interfaces;
using TypeD.Models.Providers.Interfaces;
using TypeDCore.Components;
using TypeDCore.Models.Data.Hooks;
using TypeDCore.View.Panels;
using TypeDCore.ViewModel.Panels;
using TypeOEngine.Typedeaf.Core.Entities.Drawables;
using TypeOEngine.Typedeaf.Core.Entities.Interfaces;
using TypeOEngine.Typedeaf.Core.Engine.Events;

namespace TypeOCoreTest;

[Collection("EditorStaticResources")]
public class TimelineAnimationBindingTests
{
    [Fact]
    public async Task BuiltInAnimationInstance_UsesInstanceSignalsAndUndoRemovesOnlyItsConnections()
    {
        await AvaloniaTestSession.Run(() =>
        {
            var project = ComponentCreationTests.MakeProject();
            var root = new Component
            {
                ClassName = "Owner", Namespace = "Game",
                BaseInheritedComponent = CoreComponent.EntityComponent(), Template = new EntityComponentTemplate()
            };
            typeof(TypeD.Components.ComponentTemplate).GetProperty("Component").SetValue(root.Template, root);
            root.Template.Init();
            var definition = new Component
            {
                ClassName = "BuiltinAnimation", Namespace = "Engine", ReadOnly = true,
                BaseInheritedComponent = CoreComponent.EntityComponent(), Template = new EntityComponentTemplate(),
                Interfaces = new() { typeof(IAnimationPlayer) }
            };
            var animation = new Component
            {
                ClassName = definition.ClassName, Namespace = definition.Namespace,
                BaseInheritedComponent = definition.BaseInheritedComponent, Template = new EntityComponentTemplate(),
                Interfaces = new() { typeof(IAnimationPlayer) }
            };
            animation.ID = "animation";
            var property = new Property { Name = "Clip", Type = typeof(AnimationClip),
                Value = new AnimationClip { Layers = new() { new() { Name = "Main" } } } };
            animation.Properties.Add(property);
            root.Children.Add(animation);
            typeof(Component).GetProperty(nameof(Component.ParentComponent)).SetValue(animation, root);
            var hooks = (IHookModel)Activator.CreateInstance(typeof(Component).Assembly.GetType("TypeD.Models.HookModel", true));
            var history = (ICommandHistoryModel)Activator.CreateInstance(typeof(Component).Assembly.GetType("TypeD.Models.CommandHistoryModel", true));
            var registry = Proxy<IEditorCommandRegistry>((method, _) =>
                method.Name == nameof(IEditorCommandRegistry.Register) ? new EmptyDisposable() : null);
            var provider = Proxy<IComponentProvider>((method, _) => method.Name switch
            {
                nameof(IComponentProvider.ListAll) => new List<Component> { root },
                nameof(IComponentProvider.Load) => definition,
                _ => null
            });
            var errors = new List<string>();
            var resources = Proxy<IResourceModel>((method, _) =>
            {
                var type = method.GetGenericArguments()[0];
                if (type == typeof(IHookModel)) return hooks;
                if (type == typeof(IEditorCommandRegistry)) return registry;
                if (type == typeof(ICommandHistoryModel)) return history;
                if (type == typeof(IComponentProvider)) return provider;
                if (type == typeof(INodeSelectionModel)) return Proxy<INodeSelectionModel>((_, _) => null);
                if (type == typeof(IProjectModel)) return Proxy<IProjectModel>((_, _) => null);
                if (type == typeof(ILogModel)) return Proxy<ILogModel>((method, args) =>
                {
                    if (method.Name == nameof(ILogModel.Log)) errors.Add((string)args[0]);
                    return null;
                });
                throw new InvalidOperationException(type.Name);
            });
            using var panel = new TimelinePanel(project, resources);
            hooks.Shoot(new ComponentFocusHook { Project = project, Component = animation });
            var model = Assert.IsType<TimelinePanelViewModel>(panel.DataContext);
            model.AddEvent("Footstep");
            Assert.Empty(errors);
            Assert.Empty(definition.EventGraph.Emitters);
            Assert.Single(Assert.IsType<AnimationClip>(property.Value).Layers[0].Events);
            var graphModel = typeof(CoreComponent).Assembly.GetType("TypeDCore.Code.EventGraphModel", true);
            var signals = (System.Collections.IEnumerable)graphModel.GetMethod("Signals").Invoke(null, new object[] { root, "animation", project });
            Assert.Contains(signals.Cast<object>(), signal =>
                (string)signal.GetType().GetProperty("Name").GetValue(signal) == "Footstep");
            root.EventGraph.Connections.Add(new EventConnection
            {
                Source = "animation", Signal = "Footstep", EventType = typeof(TypeOEvent).FullName
            });
            root.EventGraph.Connections.Add(new EventConnection
            {
                Source = "other", Signal = "Footstep", EventType = typeof(TypeOEvent).FullName
            });
            model.RemoveEvent();
            Assert.Equal("other", Assert.Single(root.EventGraph.Connections).Source);
            Assert.True(history.Undo());
            Assert.Equal(2, root.EventGraph.Connections.Count);
            Assert.Single(Assert.IsType<AnimationClip>(property.Value).Layers[0].Events);
            Assert.True(history.Redo());
            Assert.Equal("other", Assert.Single(root.EventGraph.Connections).Source);
            Assert.Empty(errors);
        });
    }

    [Fact]
    public async Task TimelineEvents_UpdateGraphAndUndoTogether()
    {
        await AvaloniaTestSession.Run(() =>
        {
            var project = ComponentCreationTests.MakeProject();
            var animation = new Component
            {
                ClassName = "Animation", Namespace = "Game",
                BaseInheritedComponent = CoreComponent.EntityComponent(),
                Template = new EntityComponentTemplate(), Interfaces = new() { typeof(IAnimationPlayer) }
            };
            typeof(TypeD.Components.ComponentTemplate).GetProperty("Component").SetValue(animation.Template, animation);
            animation.Template.Init();
            var property = new Property { Name = "Clip", Type = typeof(AnimationClip),
                Value = new AnimationClip { Layers = new() { new() { Name = "Main" } } } };
            animation.Properties.Add(property);
            var hooks = (IHookModel)Activator.CreateInstance(typeof(Component).Assembly.GetType("TypeD.Models.HookModel", true));
            var history = (ICommandHistoryModel)Activator.CreateInstance(typeof(Component).Assembly.GetType("TypeD.Models.CommandHistoryModel", true));
            var registry = Proxy<IEditorCommandRegistry>((method, _) =>
                method.Name == nameof(IEditorCommandRegistry.Register) ? new EmptyDisposable() : null);
            var provider = Proxy<IComponentProvider>((method, _) =>
                method.Name == nameof(IComponentProvider.ListAll) ? new List<Component> { animation } : null);
            var resources = Proxy<IResourceModel>((method, _) =>
            {
                var type = method.GetGenericArguments()[0];
                if (type == typeof(IHookModel)) return hooks;
                if (type == typeof(IEditorCommandRegistry)) return registry;
                if (type == typeof(ICommandHistoryModel)) return history;
                if (type == typeof(IComponentProvider)) return provider;
                if (type == typeof(INodeSelectionModel)) return Proxy<INodeSelectionModel>((_, _) => null);
                if (type == typeof(IProjectModel)) return Proxy<IProjectModel>((_, _) => null);
                if (type == typeof(ILogModel)) return Proxy<ILogModel>((_, _) => null);
                throw new InvalidOperationException(type.Name);
            });
            using var panel = new TimelinePanel(project, resources);
            hooks.Shoot(new ComponentFocusHook { Project = project, Component = animation });
            var model = Assert.IsType<TimelinePanelViewModel>(panel.DataContext);
            model.AddEvent("Footstep");
            Assert.True(Assert.Single(animation.EventGraph.Emitters).TimelineOwned);
            Assert.Equal("Footstep", Assert.Single(Assert.IsType<AnimationClip>(property.Value).Layers[0].Events).Name);
            Assert.True(history.Undo());
            Assert.Empty(animation.EventGraph.Emitters);
            Assert.Empty(Assert.IsType<AnimationClip>(property.Value).Layers[0].Events);
            Assert.True(history.Redo());
            Assert.Single(animation.EventGraph.Emitters);
            animation.EventGraph.Connections.Add(new EventConnection
            {
                Source = EventGraph.SelfKey, Signal = "Footstep", EventType = typeof(TypeOEvent).FullName
            });
            model.SelectEvent(model.SelectedLayer, Assert.Single(model.SelectedLayer.Events));
            model.RemoveEvent();
            Assert.Empty(animation.EventGraph.Emitters);
            Assert.Empty(animation.EventGraph.Connections);
            Assert.True(history.Undo());
            Assert.Single(animation.EventGraph.Emitters);
            Assert.Equal("Footstep", Assert.Single(animation.EventGraph.Connections).Signal);
        });
    }

    [Fact]
    public async Task Timeline_RecordsSavedPosesSupportsUndoAndReopensWithoutLosingData()
    {
        await AvaloniaTestSession.Run(() =>
        {
            Application.Current.Styles.Add(new Avalonia.Themes.Fluent.FluentTheme());
            var project = ComponentCreationTests.MakeProject();
            var animation = new Component
            {
                ClassName = "Animation", Namespace = "Game",
                BaseInheritedComponent = CoreComponent.EntityComponent(),
                Template = new EntityComponentTemplate(),
                Interfaces = new() { typeof(IAnimationPlayer) }
            };
            var clipProperty = new Property { Name = "Clip", Type = typeof(AnimationClip), Value = new AnimationClip() };
            animation.Properties.Add(clipProperty);
            var target = new Component
            {
                ClassName = "Shape", Namespace = "Game", BaseInheritedComponent = CoreComponent.DrawableComponent()
            };
            target.Properties.Add(new Property { Name = "ID", Type = typeof(string), Value = "shape" });
            target.Properties.Add(new Property { Name = "Amount", Type = typeof(int), Value = 10 });
            target.Properties.Add(new Property { Name = "DrawOrder", Type = typeof(int), Value = 99 });
            target.Properties.Add(new Property { Name = "Hidden", Type = typeof(bool), Value = true });
            var entity = new Component
            {
                ClassName = "ChildEntity", Namespace = "Game", BaseInheritedComponent = CoreComponent.EntityComponent()
            };
            entity.Properties.Add(new Property { Name = "ID", Type = typeof(string), Value = "entity" });
            entity.Properties.Add(new Property { Name = "Speed", Type = typeof(int), Value = 33 });
            animation.Children.Add(target);
            animation.Children.Add(entity);
            typeof(Component).GetProperty(nameof(Component.ParentComponent)).SetValue(target, animation);
            typeof(Component).GetProperty(nameof(Component.ParentComponent)).SetValue(entity, animation);
            var hooks = (IHookModel)Activator.CreateInstance(typeof(Component).Assembly.GetType("TypeD.Models.HookModel", true));
            var history = (ICommandHistoryModel)Activator.CreateInstance(typeof(Component).Assembly.GetType("TypeD.Models.CommandHistoryModel", true));
            var saves = new ComponentSaveContext();
            var componentPath = Path.Combine(Path.GetTempPath(), $"animation-{Guid.NewGuid():N}.component");
            var preview = new List<AnimationPreviewHook>();
            var propertyPreview = new List<PropertyPreviewHook>();
            hooks.AddHook<AnimationPreviewHook>(preview.Add);
            hooks.AddHook<PropertyPreviewHook>(propertyPreview.Add);
            CustomCommand command = null;
            var timelineFocusCount = 0;
            var registry = Proxy<IEditorCommandRegistry>((method, args) =>
            {
                if (method.Name == nameof(IEditorCommandRegistry.Register)) return new EmptyDisposable();
                if (method.Name != nameof(IEditorCommandRegistry.Execute)) return null;
                if (!command.CanExecute(args[1])) return false;
                command.Execute(args[1]);
                return true;
            });
            var resources = Proxy<IResourceModel>((method, _) =>
            {
                var type = method.GetGenericArguments()[0];
                if (type == typeof(IHookModel)) return hooks;
                if (type == typeof(IEditorCommandRegistry)) return registry;
                if (type == typeof(ICommandHistoryModel)) return history;
                if (type == typeof(INodeSelectionModel)) return Proxy<INodeSelectionModel>((method, _) =>
                {
                    if (method.Name == nameof(INodeSelectionModel.SetNoTreeActive)) timelineFocusCount++;
                    return null;
                });
                if (type == typeof(ISaveModel)) return Proxy<ISaveModel>((method, _) =>
                    method.Name == nameof(ISaveModel.GetSaveContext) ? saves : method.ReturnType == typeof(bool) ? false : null);
                if (type == typeof(IProjectModel)) return Proxy<IProjectModel>((_, _) => null);
                if (type == typeof(IComponentProvider)) return Proxy<IComponentProvider>((method, _) =>
                    method.Name == nameof(IComponentProvider.GetPath) ? componentPath : null);
                if (type == typeof(IFormatVersionModel)) return Proxy<IFormatVersionModel>((method, _) =>
                    method.Name == nameof(IFormatVersionModel.GetCurrentVersions) ? new Dictionary<string, int>() : null);
                if (type == typeof(ILogModel)) return Proxy<ILogModel>((_, _) => null);
                throw new InvalidOperationException(type.Name);
            });
            saves.Init(resources, project);
            command = (CustomCommand)Activator.CreateInstance(typeof(CoreComponent).Assembly.GetType(
                "TypeDCore.Commands.ChangePropertyCommand", true), new object[] { resources });
            using var registration = (IDisposable)command;
            using var panel = new TimelinePanel(project, resources);
            var timelineToolbar = panel.CreateTimelineToolbarControl();
            DockPanel.SetDock(timelineToolbar, Avalonia.Controls.Dock.Top);
            var window = new Window
            {
                Content = new DockPanel { Children = { timelineToolbar, panel } }, Width = 1100, Height = 460
            };
            window.Show();
            try
            {
                hooks.Shoot(new ComponentFocusHook { Project = project, Component = target });
                var model = Assert.IsType<TimelinePanelViewModel>(panel.DataContext);
                Assert.True(model.IsAnimationBound);
                Assert.Same(target, model.SelectedTarget);
                void Click(string label) => window.GetVisualDescendants().OfType<Button>()
                    .Single(button => label == "Add layer" ? button.Name == "AddLayerButton"
                        : Avalonia.Automation.AutomationProperties.GetName(button) == label)
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                void DialogButton(Window dialog, string name)
                {
                    dialog.GetVisualDescendants().OfType<Button>().Single(button => button.Name == name)
                        .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                    window.UpdateLayout();
                }
                Window ChildMenu(TimelineLayerTarget child, string command)
                {
                    Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                    window.UpdateLayout();
                    var border = panel.GetVisualDescendants().OfType<Border>()
                        .Single(item => ReferenceEquals(item.DataContext, child) && item.ContextMenu != null);
                    var point = border.TranslatePoint(new Point(8, 8), window).Value;
                    window.MouseMove(point, RawInputModifiers.None);
                    window.MouseDown(point, MouseButton.Right, RawInputModifiers.None);
                    window.MouseUp(point, MouseButton.Right, RawInputModifiers.None);
                    var menu = border.ContextMenu;
                    Assert.True(menu.IsOpen);
                    Assert.Same(child, model.SelectedLayerTarget);
                    menu.Items.OfType<MenuItem>().Single(item => Equals(item.Header, command))
                        .RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                    menu.Close();
                    Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                    return window.OwnedWindows.SingleOrDefault();
                }
                Window LayerMenu(TimelineLayer layer, string command)
                {
                    Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                    window.UpdateLayout();
                    var name = panel.GetVisualDescendants().OfType<TextBox>()
                        .Single(text => ReferenceEquals(text.DataContext, layer));
                    var row = panel.GetVisualDescendants().OfType<Border>()
                        .Single(border => ReferenceEquals(border.DataContext, layer) && border.ContextMenu != null);
                    var point = name.TranslatePoint(new Point(8, 8), window).Value;
                    window.MouseDown(point, MouseButton.Right, RawInputModifiers.None);
                    window.MouseUp(point, MouseButton.Right, RawInputModifiers.None);
                    Assert.True(row.ContextMenu.IsOpen);
                    Assert.Same(layer, model.SelectedLayer);
                    row.ContextMenu.Items.OfType<MenuItem>().Single(item => Equals(item.Header, command) && item.IsVisible)
                        .RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                    row.ContextMenu.Close();
                    Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                    return window.OwnedWindows.SingleOrDefault();
                }
                var addChild = panel.FindControl<Button>("AddChildButton");
                Assert.False(addChild.IsEnabled);
                Click("Add layer");
                Assert.True(addChild.IsEnabled);
                addChild.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var dialog = Assert.Single(window.OwnedWindows);
                var available = dialog.GetVisualDescendants().OfType<ListBox>().Single(list => list.Name == "AvailableChildren");
                Assert.Equal(2, available.Items.Count);
                available.SelectedItem = target;
                DialogButton(dialog, "ConfirmAddChild");
                Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                window.UpdateLayout();
                Border ChildRow()
                {
                    Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                    window.UpdateLayout();
                    return panel.GetVisualDescendants().OfType<Border>()
                        .Single(item => ReferenceEquals(item.DataContext, model.SelectedLayerTarget) && item.ContextMenu != null);
                }
                bool HasMarker() => ChildRow().GetVisualDescendants().OfType<TextBlock>()
                    .Single(text => text.Name == "CustomPropertiesMarker").IsVisible;
                string Tooltip() => Assert.IsType<string>(ToolTip.GetTip(ChildRow()));
                Assert.False(HasMarker());
                Assert.Contains("Amount", Tooltip());
                Assert.Contains("DrawOrder", Tooltip());
                Assert.DoesNotContain(ChildRow().GetVisualDescendants().OfType<TextBlock>(), text => text.Text == "Amount");
                dialog = ChildMenu(model.SelectedLayerTarget, "Select Properties");
                dialog.GetVisualDescendants().OfType<CheckBox>().Single(check => Equals(check.Content, "DrawOrder")).IsChecked = false;
                DialogButton(dialog, "CancelSelection");
                Assert.True(model.SelectedLayerTarget.Properties.Single(property => property.Name == "DrawOrder").IsSelected);
                dialog = ChildMenu(model.SelectedLayerTarget, "Select Properties");
                dialog.GetVisualDescendants().OfType<CheckBox>().Single(check => Equals(check.Content, "DrawOrder")).IsChecked = false;
                dialog.GetVisualDescendants().OfType<CheckBox>().Single(check => Equals(check.Content, "Hidden")).IsChecked = false;
                DialogButton(dialog, "ApplyProperties");
                Assert.True(HasMarker());
                Assert.Contains("Amount", Tooltip());
                Assert.DoesNotContain("DrawOrder", Tooltip());
                Assert.DoesNotContain("Hidden", Tooltip());
                Assert.True(history.Undo());
                Assert.True(model.SelectedLayerTarget.Properties.Single(property => property.Name == "DrawOrder").IsSelected);
                Assert.True(model.SelectedLayerTarget.Properties.Single(property => property.Name == "Hidden").IsSelected);
                Assert.False(HasMarker());
                Assert.Contains("DrawOrder", Tooltip());
                Assert.True(history.Redo());
                Assert.False(model.SelectedLayerTarget.Properties.Single(property => property.Name == "DrawOrder").IsSelected);
                Assert.False(model.SelectedLayerTarget.Properties.Single(property => property.Name == "Hidden").IsSelected);
                Assert.True(HasMarker());
                Assert.DoesNotContain("DrawOrder", Tooltip());
                dialog = ChildMenu(model.SelectedLayerTarget, "Select Properties");
                dialog.GetVisualDescendants().OfType<CheckBox>().Single(check => Equals(check.Content, "Amount")).IsChecked = false;
                DialogButton(dialog, "ApplyProperties");
                Assert.True(HasMarker());
                Assert.Equal("No properties selected", Tooltip());
                Assert.True(history.Undo());
                Assert.Contains("Amount", Tooltip());
                Click("Add keyframe");
                var saved = Assert.IsType<AnimationClip>(clipProperty.Value);
                var values = saved.Layers[0].Keyframes[0].TargetValues[target.ID];
                Assert.Equal(10, values["Amount"].GetInt32());
                Assert.DoesNotContain("DrawOrder", values.Keys);
                Assert.DoesNotContain("Hidden", values.Keys);
                Assert.Contains(animation, saves.Components);
                target.Properties.Single(property => property.Name == "Amount").Value = 20;
                model.CurrentFrame = 10;
                Click("Add keyframe");
                var surface = panel.FindControl<Panel>("SurfaceHost").Children.Single();
                int SpanPixel()
                {
                    Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                    window.UpdateLayout();
                    using var frame = window.CaptureRenderedFrame();
                    Assert.NotNull(frame);
                    using var buffer = frame.Lock();
                    var position = surface.TranslatePoint(new Point(12 + 5 * model.PixelsPerFrame, 50), window).Value
                        * window.RenderScaling;
                    return System.Runtime.InteropServices.Marshal.ReadInt32(buffer.Address,
                        (int)Math.Round(position.Y) * buffer.RowBytes + (int)Math.Round(position.X) * 4);
                }
                model.SelectKeyframe(model.SelectedLayer, 0);
                var held = SpanPixel();
                model.Interpolate = true;
                Assert.NotEqual(held, SpanPixel());
                Assert.True(history.Undo());
                Assert.Equal(held, SpanPixel());
                model.SelectKeyframe(model.SelectedLayer, 10);
                model.Interpolate = true;
                Assert.True(Assert.IsType<AnimationClip>(clipProperty.Value).Layers[0].Keyframes[1].Interpolate);
                Assert.True(history.Undo());
                Assert.False(model.Interpolate);
                Assert.True(history.Undo());
                Assert.Single(model.Layers[0].Keyframes);
                Assert.True(history.Redo());
                Assert.Equal(new[] { 0, 10 }, model.Layers[0].Keyframes);
                Assert.Contains(preview, hook => hook.Frame == 10 && ReferenceEquals(hook.Component, animation));
                Assert.Contains(propertyPreview, hook => hook.Active && hook.RequestId == preview.Last().RequestId);
                dialog = ChildMenu(model.SelectedLayerTarget, "Add to layer");
                available = dialog.GetVisualDescendants().OfType<ListBox>().Single(list => list.Name == "AvailableChildren");
                Assert.Same(entity, Assert.Single(available.Items.Cast<Component>()));
                DialogButton(dialog, "ConfirmAddChild");
                Assert.Equal(2, model.SelectedLayer.Targets.Count);
                Assert.True(history.Undo());
                Assert.Single(model.SelectedLayer.Targets);
                Assert.True(history.Redo());
                Assert.Equal(2, model.SelectedLayer.Targets.Count);
                var shape = model.SelectedLayer.Targets.Single(child => child.Id == "shape");
                model.SelectedLayerTarget = model.SelectedLayer.Targets.Single(child => child.Id == "entity");
                Assert.NotSame(shape, model.SelectedLayerTarget);
                ChildMenu(shape, "Remove from layer");
                Assert.Single(model.SelectedLayer.Targets);
                Assert.True(history.Undo());
                Assert.Equal(2, model.SelectedLayer.Targets.Count);
                Click("Add keyframe");
                Assert.Equal(33, Assert.IsType<AnimationClip>(clipProperty.Value).Layers[0].Keyframes
                    .Single(key => key.Frame == 10).TargetValues["entity"]["Speed"].GetInt32());
                dialog = LayerMenu(model.SelectedLayer, "Animation blending...");
                dialog.GetVisualDescendants().OfType<CheckBox>().Single(check => check.Name == "LayerBlend").IsChecked = true;
                dialog.GetVisualDescendants().OfType<NumericUpDown>().Single(input => input.Name == "LayerBlendWeight").Value = 35;
                DialogButton(dialog, "CancelSelection");
                Assert.False(model.SelectedLayer.Blend);
                Assert.Equal(50, model.SelectedLayer.BlendWeight);
                dialog = LayerMenu(model.SelectedLayer, "Animation blending...");
                dialog.GetVisualDescendants().OfType<CheckBox>().Single(check => check.Name == "LayerBlend").IsChecked = true;
                dialog.GetVisualDescendants().OfType<NumericUpDown>().Single(input => input.Name == "LayerBlendWeight").Value = 35;
                DialogButton(dialog, "ApplyLayerBlending");
                Assert.True(model.SelectedLayer.Blend);
                Assert.Equal(35, model.SelectedLayer.BlendWeight);
                Assert.True(history.Undo());
                Assert.False(model.SelectedLayer.Blend);
                Assert.Equal(50, model.SelectedLayer.BlendWeight);
                Assert.True(history.Redo());
                Assert.True(model.SelectedLayer.Blend);
                Assert.Equal(35, model.SelectedLayer.BlendWeight);
                LayerMenu(model.SelectedLayer, "Disable layer");
                Assert.True(model.SelectedLayer.Disabled);
                Assert.True(Assert.IsType<AnimationClip>(clipProperty.Value).Layers[0].Disabled);
                Assert.True(history.Undo());
                Assert.False(model.SelectedLayer.Disabled);
                Assert.True(history.Redo());
                Assert.True(model.SelectedLayer.Disabled);
                LayerMenu(model.SelectedLayer, "Enable layer");
                Assert.False(model.SelectedLayer.Disabled);
                LayerMenu(model.SelectedLayer, "Disable layer");
                window.UpdateLayout();
                var layerRow = panel.GetVisualDescendants().OfType<Border>()
                    .Single(border => ReferenceEquals(border.DataContext, model.SelectedLayer) && border.ContextMenu != null);
                Assert.True(layerRow.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>()
                    .Single(path => path.Name == "DisabledLayerIcon").IsVisible);
                Assert.True(layerRow.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>()
                    .Single(path => path.Name == "BlendedLayerIcon").IsVisible);
                var originalName = model.SelectedLayer.Name;
                LayerMenu(model.SelectedLayer, "Add layer");
                var extra = model.SelectedLayer;
                var beforeActive = history.Entries.Count;
                LayerMenu(model.Layers[0], "Set active layer");
                Assert.Equal(new[] { false, true }, model.Layers.Select(layer => layer.Disabled));
                Assert.Equal(beforeActive + 1, history.Entries.Count);
                Assert.Equal(new[] { false, true }, Assert.IsType<AnimationClip>(clipProperty.Value).Layers.Select(layer => layer.Disabled));
                Assert.True(history.Undo());
                Assert.Equal(new[] { true, false }, model.Layers.Select(layer => layer.Disabled));
                Assert.True(history.Redo());
                Assert.Equal(new[] { false, true }, model.Layers.Select(layer => layer.Disabled));
                model.SelectedLayer = model.Layers[1];
                panel.FindControl<Button>("SetActiveLayerButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.Equal(new[] { true, false }, model.Layers.Select(layer => layer.Disabled));
                Assert.True(history.Undo());
                Assert.Equal(new[] { false, true }, model.Layers.Select(layer => layer.Disabled));
                Assert.True(history.Undo());
                Assert.Equal(new[] { true, false }, model.Layers.Select(layer => layer.Disabled));
                extra = model.Layers[1];
                window.UpdateLayout();
                var grip = panel.GetVisualDescendants().OfType<Border>()
                    .Single(border => border.Name == "LayerDragHandle" && ReferenceEquals(border.DataContext, extra));
                var from = grip.TranslatePoint(new Point(8, 16), window).Value;
                var first = panel.GetVisualDescendants().OfType<TextBox>()
                    .Single(text => text.DataContext is TimelineLayer layer && layer.Name == originalName);
                var to = first.TranslatePoint(new Point(8, 2), window).Value;
                window.MouseDown(from, MouseButton.Left, RawInputModifiers.None);
                window.MouseMove(to, RawInputModifiers.LeftMouseButton);
                window.MouseUp(to, MouseButton.Left, RawInputModifiers.None);
                Assert.Equal(extra.Name, model.Layers[0].Name);
                Assert.True(history.Undo());
                Assert.Equal(originalName, model.Layers[0].Name);
                Assert.True(history.Redo());
                Assert.Equal(extra.Name, model.Layers[0].Name);
                LayerMenu(model.Layers[0], "Remove layer");
                Assert.Single(model.Layers);
                model.SelectKeyframe(model.SelectedLayer, 10);
                surface.Focus();
                void TimelineKey(Key key, RawInputModifiers modifiers = RawInputModifiers.None)
                {
                    window.KeyPress(key, modifiers, default, null);
                    window.KeyRelease(key, modifiers, default, null);
                    Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                    window.UpdateLayout();
                }
                TimelineKey(Key.Right, RawInputModifiers.Shift);
                Assert.Equal(new[] { 0, 11 }, model.SelectedLayer.Keyframes);
                Assert.Equal(new[] { 0, 11 }, Assert.IsType<AnimationClip>(clipProperty.Value).Layers[0].Keyframes.Select(key => key.Frame));
                Assert.True(history.Undo());
                Assert.Equal(new[] { 0, 10 }, model.SelectedLayer.Keyframes);
                Assert.True(history.Redo());
                Assert.Equal(new[] { 0, 11 }, model.SelectedLayer.Keyframes);
                Assert.True(history.Undo());
                model.SelectKeyframe(model.SelectedLayer, 10);
                TimelineKey(Key.Delete);
                Assert.Equal(new[] { 0 }, model.SelectedLayer.Keyframes);
                Assert.True(history.Undo());
                Assert.Equal(new[] { 0, 10 }, model.SelectedLayer.Keyframes);
                model.SelectKeyframe(model.SelectedLayer, 10);
                model.KeyframeLocked = true;
                Assert.True(history.Undo());
                Assert.False(model.KeyframeLocked);
                Assert.True(history.Redo());
                Assert.True(model.KeyframeLocked);
                TimelineKey(Key.Delete);
                TimelineKey(Key.Left, RawInputModifiers.Shift);
                Assert.Equal(new[] { 0, 10 }, model.SelectedLayer.Keyframes);
                Assert.True(timelineFocusCount > 0);
                var persisted = AnimationClip.FromJson(Assert.IsType<AnimationClip>(clipProperty.Value).ToJson());
                saves.SaveAction(project).GetAwaiter().GetResult();
                using var componentFile = JsonDocument.Parse(File.ReadAllText(componentPath));
                var savedClip = componentFile.RootElement.GetProperty("Properties").EnumerateArray()
                    .Single(property => property.GetProperty("Name").GetString() == "Clip").GetProperty("Value");
                Assert.Equal(persisted.ToJson(), AnimationClip.FromJson(savedClip.GetRawText()).ToJson());
                window.Close();
                Assert.Null(preview.Last().Frame);
                Assert.False(propertyPreview.Last().Active);
                Assert.Equal(preview.Last().RequestId, propertyPreview.Last().RequestId);
                using var reopened = new TimelinePanel(project, resources);
                hooks.Shoot(new ComponentFocusHook { Project = project, Component = animation });
                var reopenedModel = Assert.IsType<TimelinePanelViewModel>(reopened.DataContext);
                Assert.Equal(new[] { 0, 10 }, reopenedModel.Layers[0].Keyframes);
                Assert.Equal(persisted.ToJson(), reopenedModel.ExportClip().ToJson());
                reopenedModel.SelectKeyframe(reopenedModel.Layers[0], 10);
                Assert.True(reopenedModel.KeyframeLocked);
                animation.Children.Remove(target);
                hooks.Shoot(new ComponentRemovedHook { Parent = animation, Child = target });
                var remaining = Assert.Single(Assert.IsType<AnimationClip>(clipProperty.Value).Layers);
                Assert.Equal("entity", Assert.Single(remaining.Targets).TargetId);
                Assert.All(remaining.Keyframes, key => Assert.DoesNotContain("shape", key.TargetValues.Keys));
            }
            finally
            {
                window.Close();
                if (File.Exists(componentPath)) File.Delete(componentPath);
            }
        });
    }

    [Fact]
    public async Task Timeline_EditorCommandsWorkWithoutTimelineFocusAndHonorRebindingUndoAndDisposal()
    {
        await AvaloniaTestSession.Run(() =>
        {
            Application.Current.Styles.Add(new Avalonia.Themes.Fluent.FluentTheme());
            var project = ComponentCreationTests.MakeProject();
            var animation = new Component
            {
                ClassName = "Animation", Namespace = "Game",
                BaseInheritedComponent = CoreComponent.EntityComponent(),
                Template = new EntityComponentTemplate(), Interfaces = new() { typeof(IAnimationPlayer) }
            };
            var clipProperty = new Property { Name = "Clip", Type = typeof(AnimationClip), Value = new AnimationClip() };
            animation.Properties.Add(clipProperty);
            var child = new Component
            {
                ClassName = "Shape", Namespace = "Game", BaseInheritedComponent = CoreComponent.DrawableComponent()
            };
            child.Properties.Add(new Property { Name = "ID", Type = typeof(string), Value = "shape" });
            child.Properties.Add(new Property { Name = "Amount", Type = typeof(int), Value = 7 });
            animation.Children.Add(child);
            typeof(Component).GetProperty(nameof(Component.ParentComponent)).SetValue(child, animation);
            var assembly = typeof(Component).Assembly;
            var hooks = (IHookModel)Activator.CreateInstance(assembly.GetType("TypeD.Models.HookModel", true));
            var registry = (IEditorCommandRegistry)Activator.CreateInstance(assembly.GetType("TypeD.Models.EditorCommandRegistry", true));
            var selection = (INodeSelectionModel)Activator.CreateInstance(assembly.GetType("TypeD.Models.NodeSelectionModel", true));
            var history = (ICommandHistoryModel)Activator.CreateInstance(assembly.GetType("TypeD.Models.CommandHistoryModel", true));
            var saves = new ComponentSaveContext { Components = new List<Component> { animation } };
            var errors = new List<string>();
            var settings = new MainWindowSettingContext();
            var resources = Proxy<IResourceModel>((method, _) =>
            {
                var type = method.GetGenericArguments()[0];
                if (type == typeof(IHookModel)) return hooks;
                if (type == typeof(IEditorCommandRegistry)) return registry;
                if (type == typeof(INodeSelectionModel)) return selection;
                if (type == typeof(ICommandHistoryModel)) return history;
                if (type == typeof(ISettingModel)) return Proxy<ISettingModel>((_, _) => settings);
                if (type == typeof(ISaveModel)) return Proxy<ISaveModel>((method, _) =>
                    method.Name == nameof(ISaveModel.GetSaveContext) ? saves : method.ReturnType == typeof(bool) ? false : null);
                if (type == typeof(IProjectModel)) return Proxy<IProjectModel>((_, _) => null);
                if (type == typeof(ILogModel)) return Proxy<ILogModel>((method, args) =>
                {
                    if (method.Name == nameof(ILogModel.Log)) errors.Add(args[0]?.ToString());
                    return null;
                });
                throw new InvalidOperationException(type.Name);
            });
            registry.Init(resources);
            selection.Init(resources);
            using var selectionLifetime = (IDisposable)selection;
            using var propertyCommand = (IDisposable)Activator.CreateInstance(typeof(CoreComponent).Assembly.GetType(
                "TypeDCore.Commands.ChangePropertyCommand", true), new object[] { resources });
            hooks.Shoot(new ComponentFocusHook { Project = project, Component = animation, Root = true });
            using var panel = new TimelinePanel(project, resources);
            var model = Assert.IsType<TimelinePanelViewModel>(panel.DataContext);
            var toolbar = panel.CreateTimelineToolbarControl();
            var otherPanel = new Button { Content = "Other panel" };
            var text = new TextBox { Text = "Other text input" };
            var outside = new StackPanel { Children = { otherPanel, text } };
            DockPanel.SetDock(outside, Avalonia.Controls.Dock.Top);
            DockPanel.SetDock(toolbar, Avalonia.Controls.Dock.Top);
            var window = new Window
            {
                Content = new DockPanel { Children = { outside, toolbar, panel } }, Width = 1100, Height = 520
            };
            window.AddHandler(InputElement.KeyDownEvent, (_, e) =>
            {
                var shortcut = EditorShortcut.FromKey(e.Key.ToString(),
                    e.KeyModifiers.HasFlag(KeyModifiers.Control), e.KeyModifiers.HasFlag(KeyModifiers.Shift),
                    e.KeyModifiers.HasFlag(KeyModifiers.Alt), e.KeyModifiers.HasFlag(KeyModifiers.Meta));
                if (registry.TryExecuteShortcut(shortcut, "global")) e.Handled = true;
            }, RoutingStrategies.Tunnel);
            window.Show();
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            try
            {
                var surface = panel.FindControl<Panel>("SurfaceHost").Children.Single();
                void Press(Key key, RawInputModifiers modifiers = RawInputModifiers.Control)
                {
                    window.KeyPress(key, modifiers, default, null);
                    window.KeyRelease(key, modifiers, default, null);
                    Avalonia.Threading.Dispatcher.UIThread.RunJobs();
                    window.UpdateLayout();
                }
                var add = Assert.Single(registry.Commands, command => command.Id == "timeline.add-keyframe");
                var previous = Assert.Single(registry.Commands, command => command.Id == "timeline.previous-frame");
                var next = Assert.Single(registry.Commands, command => command.Id == "timeline.next-frame");
                Assert.Equal("Ctrl+Space", add.DefaultShortcut);
                Assert.Equal("Ctrl+Left", previous.DefaultShortcut);
                Assert.Equal("Ctrl+Right", next.DefaultShortcut);
                surface.Focus();
                Assert.False(add.CanExecute());
                Press(Key.Right);
                Assert.Equal(1, model.CurrentFrame);
                model.AddLayer();
                model.SelectedTarget = child;
                model.AddTarget();
                model.CurrentFrame = 5;
                Assert.True(add.CanExecute());
                Press(Key.Space);
                Assert.Equal(new[] { 5 }, model.SelectedLayer.Keyframes);
                Assert.Equal(7, Assert.IsType<AnimationClip>(clipProperty.Value).Layers[0].Keyframes[0]
                    .TargetValues["shape"]["Amount"].GetInt32());
                Assert.True(history.Undo());
                Assert.Empty(model.SelectedLayer.Keyframes);
                Assert.True(history.Redo());
                Assert.Equal(new[] { 5 }, model.SelectedLayer.Keyframes);
                model.TogglePlayback();
                Press(Key.Left);
                Assert.False(model.IsPlaying);
                Assert.Equal(4, model.CurrentFrame);
                Press(Key.Right);
                Assert.Equal(5, model.CurrentFrame);
                model.CurrentFrame = 0;
                Press(Key.Left);
                Assert.Equal(0, model.CurrentFrame);
                model.CurrentFrame = model.EndFrame;
                Press(Key.Right);
                Assert.Equal(model.EndFrame, model.CurrentFrame);
                model.CurrentFrame = 5;
                next.Shortcut = "Ctrl+Shift+Right";
                Press(Key.Right);
                Assert.Equal(5, model.CurrentFrame);
                Press(Key.Right, RawInputModifiers.Control | RawInputModifiers.Shift);
                Assert.Equal(6, model.CurrentFrame);
                next.Shortcut = next.DefaultShortcut;

                otherPanel.Focus();
                Assert.False(panel.IsKeyboardFocusWithin);
                Press(Key.Space);
                Press(Key.Right);
                Assert.Equal(7, model.CurrentFrame);
                Press(Key.Left);
                Assert.Equal(6, model.CurrentFrame);
                Assert.Equal(new[] { 5, 6 }, model.SelectedLayer.Keyframes);
                Assert.True(history.Undo());
                Assert.Equal(new[] { 5 }, model.SelectedLayer.Keyframes);

                hooks.Shoot(new ComponentFocusHook { Project = project, Component = child });
                Assert.True(registry.Execute("component.change-property", new ChangePropertyCommandData
                {
                    Project = project, Component = child,
                    Property = child.Properties.Single(property => property.Name == "Amount"), Value = 11
                }));
                Press(Key.Space);
                Press(Key.Right);
                Assert.Equal(7, model.CurrentFrame);
                Press(Key.Left);
                Assert.Equal(6, model.CurrentFrame);
                Assert.Same(child, selection.SelectedNode);
                Assert.False(panel.IsKeyboardFocusWithin);
                Assert.Equal(new[] { 5, 6 }, model.SelectedLayer.Keyframes);
                Assert.Equal(11, Assert.IsType<AnimationClip>(clipProperty.Value).Layers[0].Keyframes[1]
                    .TargetValues["shape"]["Amount"].GetInt32());
                Assert.True(history.Undo());
                Assert.Equal(new[] { 5 }, model.SelectedLayer.Keyframes);
                var input = Assert.Single(panel.FindControl<NumericUpDown>("FrameInput").GetVisualDescendants().OfType<TextBox>());
                input.Focus();
                Press(Key.Space);
                Press(Key.Left);
                Assert.Equal(6, model.CurrentFrame);
                Assert.False(add.CanExecute());
                text.Focus();
                Assert.False(next.CanExecute());
                toolbar.Children.OfType<Button>().Single(button => button.Name == "AddKeyframeButton").Focus();
                Press(Key.Right);
                Assert.Equal(7, model.CurrentFrame);
                Assert.Equal(new[] { 5 }, model.SelectedLayer.Keyframes);
                surface.Focus();
                panel.IsVisible = false;
                Assert.False(next.CanExecute());
                panel.IsVisible = true;
                otherPanel.Focus();
                var captured = hooks.Shoot(new CommandPaletteContextHook());
                text.Focus();
                Assert.True(registry.Execute(add.Id, captured.Parameters[add.Id]));
                Assert.Equal(new[] { 5, 7 }, model.SelectedLayer.Keyframes);
                Assert.True(history.Undo());
                Assert.Equal(new[] { 5 }, model.SelectedLayer.Keyframes);
                otherPanel.Focus();
                var otherAnimation = new Component
                {
                    ClassName = "OtherAnimation", Interfaces = new() { typeof(IAnimationPlayer) }
                };
                otherAnimation.Properties.Add(new Property { Name = "Clip", Type = typeof(AnimationClip), Value = new AnimationClip() });
                hooks.Shoot(new ComponentFocusHook { Project = project, Component = otherAnimation, Root = true });
                Assert.True(next.CanExecute());
                Assert.False(registry.Execute(next.Id, captured.Parameters[next.Id]));
                hooks.Shoot(new ComponentFocusHook { Project = ComponentCreationTests.MakeProject(), Component = animation, Root = true });
                surface.Focus();
                Assert.False(next.CanExecute());
                panel.Dispose();
                Assert.DoesNotContain(registry.Commands, command => command.Id.StartsWith("timeline.", StringComparison.Ordinal));
                Assert.Empty(hooks.Shoot(new CommandPaletteContextHook()).Parameters);
                Assert.Empty(errors);
            }
            finally { window.Close(); }
        });
    }

    private static T Proxy<T>(Func<MethodInfo, object[], object> callback) where T : class
    {
        var proxy = DispatchProxy.Create<T, ComponentCreationTests.CallbackProxy>();
        ((ComponentCreationTests.CallbackProxy)(object)proxy).Callback = callback;
        return proxy;
    }

    private sealed class EmptyDisposable : IDisposable { public void Dispose() { } }
}
