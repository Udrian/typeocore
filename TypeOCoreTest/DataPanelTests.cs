using System.Collections;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Data;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using TypeD.Commands;
using TypeD.Models.Data;
using TypeD.Models.Data.Hooks;
using TypeD.Models.Data.PropertyDefinitions;
using TypeD.Models.Data.SaveContexts;
using TypeD.Models.Interfaces;
using TypeD.Models.Providers.Interfaces;
using TypeD.ViewModel;
using TypeDCore.Components;
using TypeDCore.Models.Data.PropertyDefinitions;
using TypeDCore.View.Panels;

namespace TypeOCoreTest;

[Collection("EditorStaticResources")]
public class DataPanelTests
{
    [Fact]
    public async Task Columns_ExcludeIdAndName()
    {
        await AvaloniaTestSession.Run(() =>
        {
            var project = ComponentCreationTests.MakeProject();
            var dataType = DataType("Stats");
            dataType.Properties.Add(new Property { Name = "ID", Type = typeof(string) });
            dataType.Properties.Add(new Property { Name = "Name", Type = typeof(string) });
            project.ComponentTree.AddNode(dataType.ClassName, dataType.FullName, dataType);
            var viewModel = CreateViewModel(project, Hooks());
            try
            {
                Set(viewModel, "SelectedType", dataType.FullName);
                var columns = ((IEnumerable)Get(viewModel, "Columns")).Cast<Property>().Select(property => property.Name);
                Assert.Equal(new[] { "Health" }, columns);
            }
            finally
            {
                ((IDisposable)viewModel).Dispose();
            }
        });
    }

    [Fact]
    public async Task Rows_UsePlacedEntitiesExactTypesAndNamespaceBoundaries()
    {
        await AvaloniaTestSession.Run(() =>
        {
            var project = ComponentCreationTests.MakeProject();
            var dataType = DataType("Stats");
            var derivedType = DataType("AdvancedStats", dataType);
            var world = Scene("Game.World", "Level");
            var other = Scene("Game.WorldExtra", "OtherLevel");
            var first = Place(world, "First", DataInstance(dataType, 10));
            Place(world, "Derived", DataInstance(derivedType, 20));
            var removed = Place(world, "Removed", DataInstance(dataType, 30));
            removed.Removed = true;
            Place(other, "Second", DataInstance(dataType, 40));
            var definition = Entity("Definition");
            Add(definition, DataInstance(dataType, 50));
            foreach (var component in new[] { dataType, derivedType, world, other, definition })
                project.ComponentTree.AddNode(component.ClassName, component.FullName, component);
            var hooks = Hooks();
            var viewModel = CreateViewModel(project, hooks);
            try
            {
                Set(viewModel, "SelectedType", dataType.FullName);
                Assert.Equal(2, Rows(viewModel).Count);
                Assert.Contains(Rows(viewModel), row => ReferenceEquals(Get(row, "Entity"), first));

                Set(viewModel, "SelectedNamespace", "Game.World");
                Assert.Single(Rows(viewModel));
                Set(viewModel, "SearchText", "10");
                Assert.Single(Rows(viewModel));
                Set(viewModel, "SearchText", "40");
                Assert.Empty(Rows(viewModel));
                Set(viewModel, "SearchText", "");

                first.Children.Clear();
                hooks.Shoot(new ComponentRemovedHook { Parent = first });
                Assert.Empty(Rows(viewModel));
            }
            finally
            {
                ((IDisposable)viewModel).Dispose();
            }
        });
    }

    [Fact]
    public async Task Rows_TrackOpenComponentsAndDiscoverDataTypesFromInstances()
    {
        await AvaloniaTestSession.Run(() =>
        {
            var project = ComponentCreationTests.MakeProject();
            var externalType = DataType("ExternalStats");
            var savedScene = Scene("Game.World", "Level");
            Place(savedScene, "Saved", DataInstance(externalType, 10));
            project.ComponentTree.AddNode(savedScene.ClassName, savedScene.FullName, savedScene);
            var hooks = Hooks();
            var viewModel = CreateViewModel(project, hooks);
            try
            {
                Assert.Contains(externalType.FullName, ((IEnumerable)Get(viewModel, "DataTypes")).Cast<string>());
                Set(viewModel, "SelectedType", externalType.FullName);
                var openScene = Scene("Game.World", "Level");
                var openEntity = Place(openScene, "Open", DataInstance(externalType, 20));
                hooks.Shoot(new OpenComponentHook { Project = project, Component = openScene });
                Assert.Same(openEntity, Get(Assert.Single(Rows(viewModel)), "Entity"));
                hooks.Shoot(new CloseComponentHook { Project = project, Component = openScene });
                Assert.Contains("Saved", (string)Get(Assert.Single(Rows(viewModel)), "Path"));
            }
            finally
            {
                ((IDisposable)viewModel).Dispose();
            }
        });
    }

    [Fact]
    public async Task Rows_ShowClosestPlacementWithoutCollapsingDistinctInstances()
    {
        await AvaloniaTestSession.Run(() =>
        {
            var project = ComponentCreationTests.MakeProject();
            var dataType = DataType("Stats");
            var scene = Scene("Game.Scenes", "Level");
            var firstData = WithId(DataInstance(dataType, 10), "data-1");
            var entity = WithId(Place(scene, "Enemy", firstData), "entity-1");
            Add(entity, WithId(DataInstance(dataType, 11), "data-2"));

            var game = new Component { Namespace = "Game", ClassName = "Game" };
            var sceneInstance = WithId(Scene(scene.Namespace, scene.ClassName), "scene-1");
            Add(game, sceneInstance);
            var copiedEntity = WithId(Place(sceneInstance, "Enemy", WithId(DataInstance(dataType, 10), "data-1")), "entity-1");
            Add(copiedEntity, WithId(DataInstance(dataType, 11), "data-2"));
            var gameOnly = WithId(Place(sceneInstance, "Extra", WithId(DataInstance(dataType, 20), "data-3")), "entity-2");

            var otherScene = Scene("Game.Scenes", "OtherLevel");
            var otherEntity = WithId(Place(otherScene, "Enemy", WithId(DataInstance(dataType, 30), "data-1")), "entity-1");
            foreach (var component in new[] { dataType, scene, game, otherScene })
                project.ComponentTree.AddNode(component.ClassName, component.FullName, component);
            var viewModel = CreateViewModel(project, Hooks());
            try
            {
                Set(viewModel, "SelectedType", dataType.FullName);
                var rows = Rows(viewModel);
                Assert.Equal(4, rows.Count);
                Assert.Equal(2, rows.Count(row => ReferenceEquals(Get(row, "Entity"), entity)));
                Assert.Contains(rows, row => ReferenceEquals(Get(row, "Entity"), gameOnly));
                Assert.Contains(rows, row => ReferenceEquals(Get(row, "Entity"), otherEntity));
                Assert.DoesNotContain(rows, row => ReferenceEquals(Get(row, "Entity"), copiedEntity));

                Set(viewModel, "SelectedNamespace", "Game");
                Set(viewModel, "SearchText", "Game.Game");
                Assert.Same(gameOnly, Get(Assert.Single(Rows(viewModel)), "Entity"));
            }
            finally
            {
                ((IDisposable)viewModel).Dispose();
            }
        });
    }

    [Fact]
    public async Task ColumnDividers_DragAndFitVisibleContent()
    {
        await AvaloniaTestSession.Run(() =>
        {
            var project = ComponentCreationTests.MakeProject();
            var dataType = DataType("Stats");
            dataType.Properties.Add(new Property { Name = "Description", Type = typeof(string), Value = "" });
            var data = DataInstance(dataType, 10);
            var longValue = "A long editable value that should fit completely in the data column";
            data.Properties.Add(new Property { Name = "Description", Type = typeof(string), Value = longValue });
            var scene = Scene("Game.Scenes", "VeryLongSceneNameForColumnSizing");
            Place(scene, "EnemyWithAVeryLongInstanceName", data);
            project.ComponentTree.AddNode(dataType.ClassName, dataType.FullName, dataType);
            project.ComponentTree.AddNode(scene.ClassName, scene.FullName, scene);
            var hooks = Hooks();
            var propertyModel = Proxy<IPropertyModel>((method, args) =>
            {
                if (method.Name != nameof(IPropertyModel.Get)) return null;
                if ((Type)args[0] == typeof(int)) return new IntegerDefinition();
                if ((Type)args[0] == typeof(string)) return new TextDefinition();
                return null;
            });
            var selection = Proxy<INodeSelectionModel>((_, _) => null);
            var registry = Proxy<IEditorCommandRegistry>((_, _) => true);
            var resources = Proxy<IResourceModel>((method, _) =>
            {
                var service = method.GetGenericArguments()[0];
                if (service == typeof(IHookModel)) return hooks;
                if (service == typeof(IPropertyModel)) return propertyModel;
                if (service == typeof(INodeSelectionModel)) return selection;
                if (service == typeof(IEditorCommandRegistry)) return registry;
                if (service == typeof(ISaveModel)) return Proxy<ISaveModel>((method, _) => method.ReturnType == typeof(bool) ? false : null);
                if (service == typeof(IProjectModel)) return Proxy<IProjectModel>((_, _) => null);
                if (service == typeof(ICommandHistoryModel)) return Proxy<ICommandHistoryModel>((_, _) => null);
                if (service == typeof(IComponentProvider)) return Proxy<IComponentProvider>((_, _) => null);
                if (service == typeof(ILogModel)) return Proxy<ILogModel>((_, _) => null);
                throw new InvalidOperationException(service.Name);
            });
            using var panel = new DataPanel(project, resources);
            var viewModel = typeof(DataPanel).GetField("_viewModel", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(panel);
            Set(viewModel, "SelectedType", dataType.FullName);
            var window = new Window { Width = 1800, Height = 400, Content = panel };
            window.Show();
            window.UpdateLayout();
            var table = panel.FindControl<Grid>("Table");
            Border Divider(int index) => Assert.Single(table.Children.OfType<Border>(), child => Equals(child.Tag, index));
            Point Position(Border divider) => divider.TranslatePoint(new Point(divider.Bounds.Width / 2, 8), window).Value;

            var start = Position(Divider(0));
            var end = new Point(start.X + 80, start.Y);
            window.MouseDown(start, MouseButton.Left, RawInputModifiers.None);
            window.MouseMove(end, RawInputModifiers.LeftMouseButton);
            window.MouseUp(end, MouseButton.Left, RawInputModifiers.None);
            window.UpdateLayout();
            Assert.Equal(360, table.ColumnDefinitions[0].Width.Value, 1);
            Assert.Equal(180, table.ColumnDefinitions[1].Width.Value);
            Set(viewModel, "SearchText", "Enemy");
            window.UpdateLayout();
            Assert.Equal(360, table.ColumnDefinitions[0].Width.Value, 1);

            var path = Assert.Single(table.Children.OfType<Border>().Select(border => border.Child).OfType<TextBlock>(),
                text => text.Text?.Contains("EnemyWithAVeryLongInstanceName") == true);
            path.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            Assert.True(path.DesiredSize.Width > 280);
            DoubleClick(window, Position(Divider(0)));
            window.UpdateLayout();
            Assert.True(table.ColumnDefinitions[0].Width.Value >= path.DesiredSize.Width + 12);

            var editor = Assert.Single(panel.GetVisualDescendants().OfType<TextBox>(),
                box => box.DataContext is PropertyNode node && node.Name == "Description");
            var valueText = new TextBlock
            {
                Text = longValue,
                FontFamily = editor.FontFamily,
                FontSize = editor.FontSize,
                FontWeight = editor.FontWeight,
                FontStyle = editor.FontStyle,
                FontStretch = editor.FontStretch
            };
            valueText.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            DoubleClick(window, Position(Divider(2)));
            window.UpdateLayout();
            Assert.True(table.ColumnDefinitions[2].Width.Value >= valueText.DesiredSize.Width
                + editor.Padding.Left + editor.Padding.Right + editor.BorderThickness.Left + editor.BorderThickness.Right + 13);
            window.Close();
        });
    }

    private static void DoubleClick(Window window, Point point)
    {
        window.MouseDown(point, MouseButton.Left, RawInputModifiers.None);
        window.MouseUp(point, MouseButton.Left, RawInputModifiers.None);
        window.MouseDown(point, MouseButton.Left, RawInputModifiers.None);
        window.MouseUp(point, MouseButton.Left, RawInputModifiers.None);
    }

    [Fact]
    public async Task TemplateMode_CreatesEditsAndAppliesTemplate()
    {
        await AvaloniaTestSession.Run(() =>
        {
            var project = ComponentCreationTests.MakeProject();
            typeof(Project).GetProperty(nameof(Project.Location)).SetValue(project,
                Path.Combine(Path.GetTempPath(), $"data-template-ui-{Guid.NewGuid():N}"));
            var dataType = DataType("Stats");
            var data = DataInstance(dataType, 12);
            var scene = Scene("Game.Scenes", "Level");
            Place(scene, "Enemy", data);
            project.ComponentTree.AddNode(dataType.ClassName, dataType.FullName, dataType);
            project.ComponentTree.AddNode(scene.ClassName, scene.FullName, scene);
            var modelType = typeof(DataPanel).Assembly.GetType("TypeDCore.Models.EntityDataTemplateModel", true);
            var hook = new ExtractPropertiesHook(data);
            modelType.GetMethod("AddEditorProperty", BindingFlags.Static | BindingFlags.NonPublic)
                .Invoke(null, new object[] { hook });
            data.Properties.AddRange(hook.Properties);
            var hooks = Hooks();
            var history = (ICommandHistoryModel)Activator.CreateInstance(typeof(Component).Assembly.GetType("TypeD.Models.CommandHistoryModel", true));
            var contexts = new Dictionary<Type, SaveContext>();
            IResourceModel resources = null;
            var saves = Proxy<ISaveModel>((method, args) =>
            {
                var contextType = method.GetGenericArguments().FirstOrDefault();
                if (method.Name == nameof(ISaveModel.SaveContextExists)) return contexts.ContainsKey(contextType);
                if (method.Name != nameof(ISaveModel.GetSaveContext)) return null;
                if (!contexts.TryGetValue(contextType, out var context))
                {
                    context = (SaveContext)Activator.CreateInstance(contextType);
                    context.Init(resources, args[0]);
                    contexts.Add(contextType, context);
                }
                return context;
            });
            var properties = Proxy<IPropertyModel>((method, args) =>
                method.Name == nameof(IPropertyModel.Get) && (Type)args[0] == typeof(int) ? new IntegerDefinition() : null);
            var selection = Proxy<INodeSelectionModel>((_, _) => null);
            var commands = Proxy<IEditorCommandRegistry>((_, _) => null);
            var projects = Proxy<IProjectModel>((_, _) => null);
            var provider = Proxy<IComponentProvider>((_, _) => null);
            var log = Proxy<ILogModel>((_, _) => null);
            resources = Proxy<IResourceModel>((method, _) =>
            {
                var service = method.GetGenericArguments()[0];
                if (service == typeof(IHookModel)) return hooks;
                if (service == typeof(ICommandHistoryModel)) return history;
                if (service == typeof(ISaveModel)) return saves;
                if (service == typeof(IProjectModel)) return projects;
                if (service == typeof(INodeSelectionModel)) return selection;
                if (service == typeof(IPropertyModel)) return properties;
                if (service == typeof(IComponentProvider)) return provider;
                if (service == typeof(IEditorCommandRegistry)) return commands;
                if (service == typeof(ILogModel)) return log;
                if (service == typeof(IFormatVersionModel)) return Proxy<IFormatVersionModel>((_, _) => null);
                throw new InvalidOperationException(service.Name);
            });
            using var panel = new DataPanel(project, resources);
            var window = new Window { Content = panel };
            window.Show();
            panel.FindControl<ComboBox>("DataTypePicker").SelectedItem = dataType.FullName;
            panel.FindControl<ComboBox>("ModePicker").SelectedIndex = 1;
            panel.FindControl<Button>("AddTemplateButton").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            window.UpdateLayout();
            var editor = Assert.Single(panel.GetVisualDescendants().OfType<TextBox>(), box => Equals(box.Tag, "DataCell"));
            editor.Text = "87";
            panel.FindControl<ComboBox>("ModePicker").SelectedIndex = 0;
            window.UpdateLayout();
            var picker = Assert.Single(panel.GetVisualDescendants().OfType<ComboBox>(), box => Equals(box.Tag, "TemplatePicker"));
            picker.SelectedIndex = 1;
            Assert.Equal(87, data.Properties.Single(property => property.Name == "Health").Value);
            Assert.True(data.IsPropertyReadOnly(data.Properties.Single(property => property.Name == "Health")));
            window.UpdateLayout();
            picker = Assert.Single(panel.GetVisualDescendants().OfType<ComboBox>(), box => Equals(box.Tag, "TemplatePicker"));
            picker.SelectedIndex = 0;
            Assert.False(data.IsPropertyReadOnly(data.Properties.Single(property => property.Name == "Health")));
            window.Close();
        });
    }

    [Fact]
    public async Task Templates_LinkPropagateUndoUnlinkAndPersist()
    {
        var location = Path.Combine(Path.GetTempPath(), $"data-templates-{Guid.NewGuid():N}");
        var snapshotLocation = Path.Combine(Path.GetTempPath(), $"data-templates-snapshot-{Guid.NewGuid():N}");
        Directory.CreateDirectory(location);
        Directory.CreateDirectory(snapshotLocation);
        try
        {
            var project = ComponentCreationTests.MakeProject();
            typeof(Project).GetProperty(nameof(Project.Location)).SetValue(project, location);
            var snapshot = ComponentCreationTests.MakeProject();
            typeof(Project).GetProperty(nameof(Project.Location)).SetValue(snapshot, snapshotLocation);
            var dataType = DataType("Stats");
            dataType.Properties.Add(new Property { Name = "Payload", Type = typeof(MutableValue), Value = new MutableValue { Amount = 5 } });
            var contentType = typeof(TypeOEngine.Typedeaf.Core.Engine.Contents.Content);
            dataType.Properties.Add(new Property { Name = "Image", Type = contentType, Value = "images/default.png" });
            var firstScene = Scene("Game.Scenes", "First");
            var secondScene = Scene("Game.Scenes", "Second");
            var game = new Component { Namespace = "Game", ClassName = "Game", Template = CoreComponent.GameComponent().Template };
            var first = DataInstance(dataType, 10);
            var second = DataInstance(dataType, 20);
            first.Properties.Add(new Property { Name = "Payload", Type = typeof(MutableValue), Value = new MutableValue { Amount = 1 } });
            second.Properties.Add(new Property { Name = "Payload", Type = typeof(MutableValue), Value = new MutableValue { Amount = 2 } });
            first.Properties.Add(new Property { Name = "Image", Type = contentType, Value = "images/first.png" });
            second.Properties.Add(new Property { Name = "Image", Type = contentType, Value = "images/second.png" });
            WithId(Place(firstScene, "FirstEntity", first), "first-entity");
            WithId(Place(secondScene, "SecondEntity", second), "second-entity");
            WithId(first, "first-data");
            WithId(second, "second-data");
            var modelType = typeof(DataPanel).Assembly.GetType("TypeDCore.Models.EntityDataTemplateModel", true);
            var addMetadata = modelType.GetMethod("AddEditorProperty", BindingFlags.Static | BindingFlags.NonPublic);
            foreach (var component in new[] { first, second })
            {
                var hook = new ExtractPropertiesHook(component);
                addMetadata.Invoke(null, new object[] { hook });
                component.Properties.AddRange(hook.Properties);
            }
            var sceneCopy = WithId(Scene(firstScene.Namespace, firstScene.ClassName), "scene-instance");
            var copiedData = WithId(DataInstance(dataType, 10), "first-data");
            copiedData.Properties.Add(new Property { Name = "Payload", Type = typeof(MutableValue), Value = new MutableValue { Amount = 1 } });
            copiedData.Properties.Add(new Property { Name = "Image", Type = contentType, Value = "images/first.png" });
            var copiedHook = new ExtractPropertiesHook(copiedData);
            addMetadata.Invoke(null, new object[] { copiedHook });
            copiedData.Properties.AddRange(copiedHook.Properties);
            copiedData.OveriddenProperties = copiedData.Properties.Select(property => new Property(property)).ToList();
            Add(game, sceneCopy);
            WithId(Place(sceneCopy, "FirstEntity", copiedData), "first-entity");
            foreach (var component in new[] { dataType, firstScene, secondScene, game })
                project.ComponentTree.AddNode(component.ClassName, component.FullName, component);
            var hooks = Hooks();
            var history = (ICommandHistoryModel)Activator.CreateInstance(typeof(Component).Assembly.GetType("TypeD.Models.CommandHistoryModel", true));
            var contexts = new Dictionary<Type, SaveContext>();
            IResourceModel resources = null;
            var saves = Proxy<ISaveModel>((method, args) =>
            {
                var contextType = method.GetGenericArguments().FirstOrDefault();
                if (method.Name == nameof(ISaveModel.SaveContextExists)) return contexts.ContainsKey(contextType);
                if (method.Name != nameof(ISaveModel.GetSaveContext)) return null;
                if (!contexts.TryGetValue(contextType, out var context))
                {
                    context = (SaveContext)Activator.CreateInstance(contextType);
                    context.Init(resources, args[0]);
                    contexts.Add(contextType, context);
                }
                return context;
            });
            var projects = Proxy<IProjectModel>((_, _) => null);
            var selection = Proxy<INodeSelectionModel>((_, _) => null);
            var contentDefinition = new ContentPropertyDefinition(Proxy<IContentProvider>((_, _) => null));
            var properties = Proxy<IPropertyModel>((method, args) =>
                method.Name == nameof(IPropertyModel.Get) && (Type)args[0] == contentType ? contentDefinition : null);
            var provider = Proxy<IComponentProvider>((method, args) => method.Name == nameof(IComponentProvider.GetPath)
                ? Path.Combine(location, $"{((Component)args[1]).ClassName}.component") : null);
            var formats = Proxy<IFormatVersionModel>((method, _) =>
                method.Name == nameof(IFormatVersionModel.GetCurrentVersions) ? new Dictionary<string, int>() : null);
            var commands = Proxy<IEditorCommandRegistry>((method, _) =>
                method.Name == nameof(IEditorCommandRegistry.Register) ? new EmptyDisposable() : null);
            resources = Proxy<IResourceModel>((method, _) =>
            {
                var service = method.GetGenericArguments()[0];
                if (service == typeof(IHookModel)) return hooks;
                if (service == typeof(ICommandHistoryModel)) return history;
                if (service == typeof(ISaveModel)) return saves;
                if (service == typeof(IProjectModel)) return projects;
                if (service == typeof(INodeSelectionModel)) return selection;
                if (service == typeof(IPropertyModel)) return properties;
                if (service == typeof(IComponentProvider)) return provider;
                if (service == typeof(IFormatVersionModel)) return formats;
                if (service == typeof(IEditorCommandRegistry)) return commands;
                throw new InvalidOperationException(service.Name);
            });
            object NewModel() => Activator.CreateInstance(modelType, BindingFlags.Instance | BindingFlags.NonPublic,
                null, new object[] { project, resources }, null);
            object model = NewModel();
            object Call(string method, params object[] args) =>
                modelType.GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic).Invoke(model, args);
            var template = Call("Create", dataType);
            var pendingReload = NewModel();
            var pendingTemplates = (IEnumerable)modelType.GetMethod("ForType", BindingFlags.Instance | BindingFlags.NonPublic)
                .Invoke(pendingReload, new object[] { dataType.FullName });
            Assert.Single(pendingTemplates.Cast<object>());
            ((IDisposable)pendingReload).Dispose();
            Call("SetTemplate", first, template);
            Call("SetTemplate", second, template);
            var firstHealth = first.Properties.Single(property => property.Name == "Health");
            var secondHealth = second.Properties.Single(property => property.Name == "Health");
            Assert.Equal(0, firstHealth.Value);
            Assert.Equal(0, secondHealth.Value);
            Assert.Equal(0, copiedData.Properties.Single(property => property.Name == "Health").Value);
            Assert.Equal(Get(template, "Id"), copiedData.Properties.Single(property => property.Name == "$TypeD.EntityDataTemplate").Value);
            var firstPayload = (MutableValue)first.Properties.Single(property => property.Name == "Payload").Value;
            var secondPayload = (MutableValue)second.Properties.Single(property => property.Name == "Payload").Value;
            Assert.Equal(5, firstPayload.Amount);
            Assert.NotSame(firstPayload, secondPayload);
            Assert.Equal("images/default.png", first.Properties.Single(property => property.Name == "Image").Value);
            Assert.True(new PropertyNode(first, firstHealth, (_, _) => { }).ReadOnly);
            var commandType = typeof(CoreComponent).Assembly.GetType("TypeDCore.Commands.ChangePropertyCommand", true);
            var command = (CustomCommand)Activator.CreateInstance(commandType, new object[] { resources });
            Assert.False(command.CanExecute(new ChangePropertyCommandData
                { Project = project, Component = first, Property = firstHealth, Value = 12 }));

            var editor = (Component)Call("CreateEditor", template, dataType);
            var editorHealth = editor.Properties.Single(property => property.Name == "Health");
            Call("Update", template, editorHealth, 99);
            Assert.Equal(99, firstHealth.Value);
            Assert.Equal(99, secondHealth.Value);
            Assert.Equal(99, copiedData.Properties.Single(property => property.Name == "Health").Value);
            Assert.Equal(99, copiedData.OveriddenProperties.Single(property => property.Name == "Health").Value);
            var reloadedFirstScene = Scene("Game.Scenes", "First");
            var reloadedSecondScene = Scene("Game.Scenes", "Second");
            var reloadedGame = new Component { Namespace = "Game", ClassName = "Game", Template = CoreComponent.GameComponent().Template };
            var reloadedSceneCopy = WithId(Scene(firstScene.Namespace, firstScene.ClassName), "scene-instance");
            var reloadedCopy = WithId(DataInstance(dataType, 99), "first-data");
            reloadedCopy.Properties.Add(new Property { Name = "Payload", Type = typeof(MutableValue), Value = new MutableValue { Amount = 5 } });
            reloadedCopy.Properties.Add(new Property { Name = "Image", Type = contentType, Value = "images/default.png" });
            var reloadedCopyHook = new ExtractPropertiesHook(reloadedCopy);
            addMetadata.Invoke(null, new object[] { reloadedCopyHook });
            reloadedCopy.Properties.AddRange(reloadedCopyHook.Properties);
            reloadedCopy.Properties.Single(property => property.Name == "$TypeD.EntityDataTemplate").Value = Get(template, "Id");
            reloadedCopy.OveriddenProperties = reloadedCopy.Properties.Select(property => new Property(property)).ToList();
            Add(reloadedGame, reloadedSceneCopy);
            WithId(Place(reloadedSceneCopy, "FirstEntity", reloadedCopy), "first-entity");
            var reloadedFirst = WithId(DataInstance(dataType, 99), "first-data");
            var reloadedSecond = WithId(DataInstance(dataType, 99), "second-data");
            reloadedFirst.Properties.Add(new Property { Name = "Payload", Type = typeof(MutableValue), Value = firstPayload });
            reloadedSecond.Properties.Add(new Property { Name = "Payload", Type = typeof(MutableValue), Value = secondPayload });
            reloadedFirst.Properties.Add(new Property { Name = "Image", Type = contentType, Value = "images/default.png" });
            reloadedSecond.Properties.Add(new Property { Name = "Image", Type = contentType, Value = "images/default.png" });
            WithId(Place(reloadedFirstScene, "FirstEntity", reloadedFirst), "first-entity");
            WithId(Place(reloadedSecondScene, "SecondEntity", reloadedSecond), "second-entity");
            foreach (var pair in new[] { (Original: first, Reloaded: reloadedFirst), (Original: second, Reloaded: reloadedSecond) })
            {
                var hook = new ExtractPropertiesHook(pair.Reloaded);
                addMetadata.Invoke(null, new object[] { hook });
                pair.Reloaded.Properties.AddRange(hook.Properties);
                pair.Reloaded.Properties.Single(property => property.Name == "$TypeD.EntityDataTemplate").Value =
                    pair.Original.Properties.Single(property => property.Name == "$TypeD.EntityDataTemplate").Value;
            }
            project.ComponentTree.Clear();
            foreach (var component in new[] { dataType, reloadedFirstScene, reloadedSecondScene, reloadedGame })
                project.ComponentTree.AddNode(component.ClassName, component.FullName, component);
            contexts.Remove(typeof(ComponentSaveContext));
            first = reloadedFirst;
            second = reloadedSecond;
            firstHealth = first.Properties.Single(property => property.Name == "Health");
            secondHealth = second.Properties.Single(property => property.Name == "Health");
            var replacementModel = NewModel();
            ((IDisposable)model).Dispose();
            model = replacementModel;
            template = ((IEnumerable)Call("ForType", dataType.FullName)).Cast<object>().Single();
            Assert.True(history.Undo());
            Assert.Equal(0, firstHealth.Value);
            Assert.Equal(0, secondHealth.Value);
            Assert.Equal(0, reloadedCopy.Properties.Single(property => property.Name == "Health").Value);
            Assert.Equal(0, ((Component)Call("CreateEditor", template, dataType)).Properties
                .Single(property => property.Name == "Health").Value);
            Assert.True(history.Redo());
            Assert.Equal(99, firstHealth.Value);
            Assert.Equal(99, reloadedCopy.Properties.Single(property => property.Name == "Health").Value);
            editor = (Component)Call("CreateEditor", template, dataType);
            editorHealth = editor.Properties.Single(property => property.Name == "Health");
            Call("SetTemplate", second, null);
            Assert.False(new PropertyNode(second, secondHealth, (_, _) => { }).ReadOnly);
            Call("Update", template, editorHealth, 43);
            Assert.Equal(43, firstHealth.Value);
            Assert.Equal(99, secondHealth.Value);
            Assert.Equal(43, reloadedCopy.Properties.Single(property => property.Name == "Health").Value);

            var editorSave = (EditorDataSaveContext)contexts[typeof(EditorDataSaveContext)];
            await editorSave.SaveAction(project);
            await editorSave.SaveAutosaveAction(project, snapshot);
            var templateFile = EditorDataSaveContext.GetPath(project, "entity-data-templates.json");
            var snapshotFile = EditorDataSaveContext.GetPath(snapshot, "entity-data-templates.json");
            Assert.Equal(File.ReadAllText(templateFile), File.ReadAllText(snapshotFile));
            project.IsClosing = true;
            await ((ComponentSaveContext)contexts[typeof(ComponentSaveContext)]).SaveAction(project);
            using var saved = JsonDocument.Parse(File.ReadAllText(Path.Combine(location, "First.component")));
            var savedProperties = saved.RootElement.GetProperty("Children")[0].GetProperty("Children")[0].GetProperty("Properties");
            Assert.Contains(savedProperties.EnumerateArray(), property => property.GetProperty("Name").GetString() == "$TypeD.EntityDataTemplate");

            ((IDisposable)model).Dispose();
            contexts.Clear();
            model = NewModel();
            var reloaded = ((IEnumerable)Call("ForType", dataType.FullName)).Cast<object>().Single();
            Assert.Equal("New template", Get(reloaded, "Name"));
            var reloadedEditor = (Component)Call("CreateEditor", reloaded, dataType);
            Assert.Equal(43, reloadedEditor.Properties.Single(property => property.Name == "Health").Value);
            Call("RenameType", dataType.FullName, "Game.Data.RenamedStats");
            Assert.Empty(((IEnumerable)Call("ForType", dataType.FullName)).Cast<object>());
            Assert.Single(((IEnumerable)Call("ForType", "Game.Data.RenamedStats")).Cast<object>());
            ((IDisposable)model).Dispose();
            ((IDisposable)command).Dispose();
        }
        finally
        {
            if (Directory.Exists(location)) Directory.Delete(location, true);
            if (Directory.Exists(snapshotLocation)) Directory.Delete(snapshotLocation, true);
        }
    }

    [Fact]
    public async Task EditingCell_UsesExplicitComponentAndSupportsUndoRedo()
    {
        await AvaloniaTestSession.Run(() =>
        {
            var project = ComponentCreationTests.MakeProject();
            var dataType = DataType("Stats");
            var scene = Scene("Game.World", "Level");
            var data = DataInstance(dataType, 10);
            Place(scene, "First", data);
            project.ComponentTree.AddNode(dataType.ClassName, dataType.FullName, dataType);
            project.ComponentTree.AddNode(scene.ClassName, scene.FullName, scene);
            var hooks = Hooks();
            var history = (ICommandHistoryModel)Activator.CreateInstance(typeof(Component).Assembly.GetType("TypeD.Models.CommandHistoryModel", true));
            var saves = new ComponentSaveContext();
            var saveModel = Proxy<ISaveModel>((method, _) => method.Name == nameof(ISaveModel.GetSaveContext) ? saves
                : method.ReturnType == typeof(bool) ? false : null);
            var projects = Proxy<IProjectModel>((_, _) => null);
            var selection = Proxy<INodeSelectionModel>((_, _) => null);
            var path = Path.Combine(Path.GetTempPath(), $"datapanel-{Guid.NewGuid():N}.component");
            var provider = Proxy<IComponentProvider>((method, _) => method.Name == nameof(IComponentProvider.GetPath) ? path : null);
            var formats = Proxy<IFormatVersionModel>((method, _) =>
                method.Name == nameof(IFormatVersionModel.GetCurrentVersions) ? new Dictionary<string, int>() : null);
            var propertyModel = Proxy<IPropertyModel>((method, args) =>
                method.Name == nameof(IPropertyModel.Get) && (Type)args[0] == typeof(int) ? new IntegerDefinition() : null);
            CustomCommand change = null;
            var registry = Proxy<IEditorCommandRegistry>((method, args) =>
            {
                if (method.Name == nameof(IEditorCommandRegistry.Register)) return new EmptyDisposable();
                if (method.Name == nameof(IEditorCommandRegistry.Execute))
                {
                    if (!change.CanExecute(args[1])) return false;
                    change.Execute(args[1]);
                    return true;
                }
                return null;
            });
            var resources = Proxy<IResourceModel>((method, _) =>
            {
                var service = method.GetGenericArguments()[0];
                if (service == typeof(IHookModel)) return hooks;
                if (service == typeof(ICommandHistoryModel)) return history;
                if (service == typeof(ISaveModel)) return saveModel;
                if (service == typeof(IProjectModel)) return projects;
                if (service == typeof(INodeSelectionModel)) return selection;
                if (service == typeof(IPropertyModel)) return propertyModel;
                if (service == typeof(IComponentProvider)) return provider;
                if (service == typeof(IFormatVersionModel)) return formats;
                if (service == typeof(IEditorCommandRegistry)) return registry;
                if (service == typeof(ILogModel)) return Proxy<ILogModel>((_, _) => null);
                throw new InvalidOperationException(service.Name);
            });
            saves.Init(resources, project);
            var commandType = typeof(CoreComponent).Assembly.GetType("TypeDCore.Commands.ChangePropertyCommand", true);
            change = (CustomCommand)Activator.CreateInstance(commandType, new object[] { resources });
            using var panel = new DataPanel(project, resources);
            var vm = typeof(DataPanel).GetField("_viewModel", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(panel);
            var picker = panel.FindControl<ComboBox>("DataTypePicker");
            picker.SelectedItem = dataType.FullName;
            Assert.Equal(dataType.FullName, Get(vm, "SelectedType"));
            hooks.Shoot(new ComponentTreeBuiltHook(project.ComponentTree));
            Assert.Equal(dataType.FullName, picker.SelectedItem);
            var window = new Window { Content = panel };
            window.Show();
            window.UpdateLayout();
            var editor = Assert.Single(panel.GetVisualDescendants().OfType<TextBox>(), box => Equals(box.Tag, "DataCell"));
            editor.Text = "25";
            Assert.Equal(25, data.Properties[0].Value);
            Assert.Same(scene, Assert.Single(saves.Components));
            Assert.True(history.Undo());
            Assert.Equal(10, data.Properties[0].Value);
            Assert.Equal("10", editor.Text);
            Assert.True(history.Redo());
            Assert.Equal(25, data.Properties[0].Value);
            try
            {
                project.IsClosing = true;
                saves.SaveAction(project).GetAwaiter().GetResult();
                using var saved = JsonDocument.Parse(File.ReadAllText(path));
                var savedData = saved.RootElement.GetProperty("Children")[0].GetProperty("Children")[0];
                var savedProperty = savedData.GetProperty("Properties")[0];
                Assert.Equal("Health", savedProperty.GetProperty("Name").GetString());
                Assert.Equal(25, savedProperty.GetProperty("Value").GetInt32());
            }
            finally
            {
                if (File.Exists(path)) File.Delete(path);
            }
            window.Close();
            ((IDisposable)change).Dispose();
        });
    }

    private static Component DataType(string name, Component parent = null)
    {
        var type = new Component { Namespace = "Game.Data", ClassName = name, BaseInheritedComponent = parent ?? CoreComponent.EntityDataComponent() };
        type.Properties.Add(new Property { Name = "Health", Type = typeof(int), Value = 0 });
        return type;
    }

    private static Component DataInstance(Component type, int value)
    {
        var data = new Component { Namespace = type.Namespace, ClassName = type.ClassName, BaseInheritedComponent = type.BaseInheritedComponent };
        data.Properties.Add(new Property { Name = "Health", Type = typeof(int), Value = value });
        return data;
    }

    private static Component Entity(string name) => new()
    {
        Namespace = "Game.Entities",
        ClassName = name,
        BaseInheritedComponent = CoreComponent.EntityComponent()
    };

    private static Component Scene(string ns, string name) => new()
    {
        Namespace = ns,
        ClassName = name,
        BaseInheritedComponent = CoreComponent.SceneComponent(),
        Template = CoreComponent.SceneComponent().Template
    };

    private static Component Place(Component parent, string name, Component data)
    {
        var entity = Entity(name);
        Add(parent, entity);
        Add(entity, data);
        return entity;
    }

    private static void Add(Component parent, Component child)
    {
        parent.Children.Add(child);
        typeof(Component).GetProperty(nameof(Component.ParentComponent)).SetValue(child, parent);
    }

    private static Component WithId(Component component, string id)
    {
        component.Properties.Add(new Property { Name = "ID", Type = typeof(string), Value = id });
        return component;
    }

    private static IHookModel Hooks() => (IHookModel)Activator.CreateInstance(typeof(Component).Assembly.GetType("TypeD.Models.HookModel", true));
    private static object CreateViewModel(Project project, IHookModel hooks) =>
        Activator.CreateInstance(typeof(CoreComponent).Assembly.GetType("TypeDCore.ViewModel.Panels.DataPanelViewModel", true), new object[] { project, hooks, null });
    private static void Set(object obj, string name, object value) => obj.GetType().GetProperty(name).SetValue(obj, value);
    private static object Get(object obj, string name) => obj.GetType().GetProperty(name).GetValue(obj);
    private static List<object> Rows(object viewModel) => ((IEnumerable)Get(viewModel, "Rows")).Cast<object>().ToList();

    private static T Proxy<T>(Func<MethodInfo, object[], object> callback) where T : class
    {
        var proxy = DispatchProxy.Create<T, ComponentCreationTests.CallbackProxy>();
        ((ComponentCreationTests.CallbackProxy)(object)proxy).Callback = callback;
        return proxy;
    }

    private sealed class EmptyDisposable : IDisposable { public void Dispose() { } }

    public sealed class MutableValue
    {
        public int Amount { get; set; }
    }

    private sealed class IntegerDefinition : IPropertyDefinition
    {
        public Type Type => typeof(int);
        public Type ValueType => typeof(int);
        public Type PropertyTemplateType => typeof(int);
        public JsonConverter JsonConverter => null;
        public string ToCode(object value) => value.ToString();
        public PropertyNode CreateNode(Component component, Property property, Action<PropertyNode, object> changed) => new Int32PropertyNode(component, property, changed);
        public IDataTemplate CreateTemplate() => new FuncDataTemplate<PropertyNode>((_, _) =>
        {
            var editor = new TextBox { Tag = "DataCell" };
            editor.Bind(TextBox.TextProperty, new Binding("Value") { Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged });
            return editor;
        });
    }

    private sealed class TextDefinition : IPropertyDefinition
    {
        public Type Type => typeof(string);
        public Type ValueType => typeof(string);
        public Type PropertyTemplateType => typeof(string);
        public JsonConverter JsonConverter => null;
        public string ToCode(object value) => value.ToString();
        public PropertyNode CreateNode(Component component, Property property, Action<PropertyNode, object> changed) => new(component, property, changed);
        public IDataTemplate CreateTemplate() => new FuncDataTemplate<PropertyNode>((_, _) =>
        {
            var editor = new TextBox();
            editor.Bind(TextBox.TextProperty, new Binding("Value") { Mode = BindingMode.TwoWay });
            return editor;
        });
    }
}
