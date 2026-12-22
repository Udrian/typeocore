using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Dock.Model.Core;
using TypeD;
using TypeD.Models;
using TypeD.Models.Data;
using TypeD.Models.Data.Hooks;
using TypeD.Models.Data.SettingContexts;
using TypeD.Models.Interfaces;
using TypeD.Models.Providers.Interfaces;
using TypeD.View;
using TypeD.View.TreeNodes;
using TypeDCore.Commands;
using TypeDCore.Commands.Data;
using TypeDCore.Components;
using TypeDCore.Models;
using TypeDCore.Models.Data;
using TypeDCore.Models.Data.PropertyDefinitions;
using TypeDCore.Models.Data.SettingContexts;
using TypeDCore.Models.Data.Hooks;
using TypeOEngine.Typedeaf.Core.Common;
using TypeDCore.Models.Interfaces;
using TypeDCore.View.Viewer;
using TypeDCore.View.Panels;
using TypeDCore.View.Dialogs.Project;
using TypeDCore.ViewModel.Dialogs.Project;
using TypeOEngine.Typedeaf.Core;
using TypeOEngine.Typedeaf.Core.Attributes;
using TypeOEngine.Typedeaf.Core.Engine.Events;

namespace TypeDCore
{
    internal class TypeDCoreInitializer : TypeDModuleInitializer
    {
        public override IEnumerable<FormatVersionDefinition> FormatVersions =>
        [
            new FormatVersionDefinition(FormatDocumentKind.Component, 1,
                new Dictionary<int, Action<JsonObject>> { [0] = UpgradeDrawableTemplate })
        ];

        private static void UpgradeDrawableTemplate(JsonObject component)
        {
            if (component["TemplateClass"]?.GetValue<string>() == "TypeDCore.Components.DrawableComponentTemplate")
                component["TemplateClass"] = CoreComponent.DrawableComponent().Template.GetType().FullName;
        }

        // Project
        Project Project { get; set; }

        // Providers
        IComponentProvider ComponentProvider { get; set; }
        IContentProvider ContentProvider { get; set; }

        // Models
        ITypeDCoreProjectModel TypeDCoreProjectModel { get; set; }
        ITypeDCoreRestoreModel TypeDCoreRestoreModel { get; set; }
        ISettingModel SettingModel { get; set; }
        IPanelModel PanelModel { get; set; }
        IComponentModel ComponentModel { get; set; }
        IPropertyModel PropertyModel { get; set; }
        IEditorCommandRegistry EditorCommandRegistry { get; set; }
        INodeSelectionModel NodeSelectionModel { get; set; }
        IGameLogModel GameLogModel { get; set; }
        EditorToolModel EditorToolModel { get; set; }
        DataPanel DataPanel { get; set; }
        GraphPanel GraphPanel { get; set; }
        TimelinePanel TimelinePanel { get; set; }
        EntityDataTemplateModel EntityDataTemplates { get; set; }

        // Commands
        CreateComponentTypeCommand CreateComponentTypeCommand { get; set; }
        CreateEntityTypeCommand CreateEntityTypeCommand { get; set; }
        CreateSceneTypeCommand CreateSceneTypeCommand { get; set; }
        CreateDrawableTypeCommand CreateDrawableTypeCommand { get; set; }
        DeleteComponentTypeCommand DeleteComponentTypeCommand { get; set; }
        EditComponentTypeCommand EditComponentTypeCommand { get; set; }
        ChangeComponentIconCommand ChangeComponentIconCommand { get; set; }
        SetStartSceneCommand SetStartSceneCommand { get; set; }
        AddNodeCommand AddNodeCommand { get; set; }
        RemoveNodeCommand RemoveNodeCommand { get; set; }
        ComponentMoveCommand ComponentMoveCommand { get; set; }
        RestoreNodeCommand RestoreNodeCommand { get; set; }
        TogglePublicNodeCommand TogglePublicNodeCommand { get; set; }
        ChangePropertyCommand ChangePropertyCommand { get; set; }
        SetEntityDataTemplateCommand SetEntityDataTemplateCommand { get; set; }
        AddCustomPropertyCommand AddCustomPropertyCommand { get; set; }
        EditCustomPropertyCommand EditCustomPropertyCommand { get; set; }
        RemoveCustomPropertyCommand RemoveCustomPropertyCommand { get; set; }
        OpenComponentCommand OpenComponentCommand { get; set; }
        CloseComponentCommand CloseComponentCommand { get; set; }
        OpenInExternalCommand OpenInExternalCommand { get; set; }
        TeleportToSelectionCommand TeleportToSelectionCommand { get; set; }
        ResetViewCommand ResetViewCommand { get; set; }
        DuplicateNodeCommand DuplicateNodeCommand { get; set; }
        CopyNodeCommand CopyNodeCommand { get; set; }
        PasteNodeCommand PasteNodeCommand { get; set; }

        // Functions
        public override void Initializer(Project project)
        {
            Project = project;

            // Models
            PropertyModel = Resources.Get<IPropertyModel>();
            NodeSelectionModel = Resources.Get<INodeSelectionModel>();

            // Properties
            PropertyModel.Register(new Vec2PropertyDefinition());
            PropertyModel.Register(new Vec2iPropertyDefinition());
            PropertyModel.Register(new ColorPropertyDefinition());
            PropertyModel.Register(new AnimationClipPropertyDefinition());
            PropertyModel.Register(new ContentPropertyDefinition(Resources.Get<IContentProvider>()));
            Resources.Get<ISettingModel>().InitContext<ViewerSettingContext>(project);
            Resources.Get<ISettingModel>().InitContext<OutputSettingContext>(project);
            Resources.Get<ISettingModel>().InitContext<ComponentCreationSettingContext>(project);
            Resources.Get<ISettingModel>().InitContext<PropertyCreationSettingContext>(project);

            // Internal Models
            TypeDCoreProjectModel = new TypeDCoreProjectModel();
            TypeDCoreRestoreModel = new TypeDCoreRestoreModel();
            EditorToolModel = new EditorToolModel();

            Resources.Add(new List<object>() {
                 TypeDCoreProjectModel,
                 TypeDCoreRestoreModel,
                 EditorToolModel
            });

            // Providers
            ComponentProvider = Resources.Get<IComponentProvider>();
            ContentProvider = Resources.Get<IContentProvider>();
            // Models
            SettingModel = Resources.Get<ISettingModel>();
            PanelModel = Resources.Get<IPanelModel>();
            ComponentModel = Resources.Get<IComponentModel>();
            EditorCommandRegistry = Resources.Get<IEditorCommandRegistry>();
            GameLogModel = Resources.Get<IGameLogModel>();
            ApplyGameLogColors(SettingModel.GetContext<OutputSettingContext>());
            ApplyViewerDisplaySettings();

            // Commands
            EntityDataTemplates = new EntityDataTemplateModel(project, Resources);
            CreateComponentTypeCommand = new CreateComponentTypeCommand(project, Resources);
            CreateEntityTypeCommand = new CreateEntityTypeCommand(project, Resources);
            CreateSceneTypeCommand = new CreateSceneTypeCommand(project, Resources);
            CreateDrawableTypeCommand = new CreateDrawableTypeCommand(project, Resources);
            DeleteComponentTypeCommand = new DeleteComponentTypeCommand(Resources);
            EditComponentTypeCommand = new EditComponentTypeCommand(Resources, EntityDataTemplates);
            ChangeComponentIconCommand = new ChangeComponentIconCommand(Resources);
            SetStartSceneCommand = new SetStartSceneCommand(Resources);
            AddNodeCommand = new AddNodeCommand(Resources);
            RemoveNodeCommand = new RemoveNodeCommand(Resources);
            ComponentMoveCommand = new ComponentMoveCommand(Resources);
            RestoreNodeCommand = new RestoreNodeCommand(Resources);
            TogglePublicNodeCommand = new TogglePublicNodeCommand(Resources);
            ChangePropertyCommand = new ChangePropertyCommand(Resources);
            SetEntityDataTemplateCommand = new SetEntityDataTemplateCommand(Resources, EntityDataTemplates);
            AddCustomPropertyCommand = new AddCustomPropertyCommand(Resources);
            EditCustomPropertyCommand = new EditCustomPropertyCommand(Resources);
            RemoveCustomPropertyCommand = new RemoveCustomPropertyCommand(Resources);
            OpenComponentCommand = new OpenComponentCommand(project, Resources);
            CloseComponentCommand = new CloseComponentCommand(Resources);
            OpenInExternalCommand = new OpenInExternalCommand(project, Resources);
            TeleportToSelectionCommand = new TeleportToSelectionCommand(Resources);
            ResetViewCommand = new ResetViewCommand(Resources);
            DuplicateNodeCommand = new DuplicateNodeCommand(Resources);
            CopyNodeCommand = new CopyNodeCommand(Resources);
            PasteNodeCommand = new PasteNodeCommand(Resources);

            // Hooks
            Hooks.AddHook<ProjectCreateHook>(ProjectCreate);
            Hooks.AddHook<InitUIHook>(InitUI);
            Hooks.AddHook<ComponentTypeBrowserContextMenuOpenedHook>(ComponentTypeBrowserContextMenuOpened);
            Hooks.AddHook<ComponentContextMenuHook>(ComponentContextMenuOpened);
            Hooks.AddHook<OptionsHook>(OptionsWindowOpened);
            Hooks.AddHook<ExtractPropertiesHook>(ExtractProperties);
            Hooks.AddHook<PropertyChangedHook>(ContentPropertyChanged);
            Hooks.AddHook<NodeClipboardPositionHook>(PositionPastedNode);
            Hooks.AddHook<CreateComponentDialogHook>(CreateComponentDialogRequested);
            Hooks.AddHook<AddCustomPropertyDialogHook>(AddCustomPropertyDialogRequested);
            Hooks.AddHook<PropertyContextMenuHook>(PropertyContextMenuRequested);
            Hooks.AddHook<EventGraphPayloadPropertyHook>(ConfigureLogicStatesPayload);

            // Settings

            // Viewers
            PanelModel.AddViewer<ConsoleViewer>();
            PanelModel.AttachPanel("typed_viewer", "Viewer", new ViewerPanel(project), Alignment.Unset);
            PanelModel.AttachPanel("typed_content", "Content", new ContentPanel(project), Alignment.Bottom);
            DataPanel = new DataPanel(project, Resources, EntityDataTemplates);
            PanelModel.AttachPanel("typed_data", "Data", DataPanel, Alignment.Bottom);
            GraphPanel = new GraphPanel(project, Resources);
            PanelModel.AttachPanel("typed_graph", "Graph", GraphPanel, Alignment.Unset);
            TimelinePanel = new TimelinePanel(project, Resources);
            PanelModel.AttachPanel("typed_timeline", "Timeline", TimelinePanel, Alignment.Bottom);

            // Data
            ComponentProvider.AddBaseTypeComponent(CoreComponent.EntityComponent());
            ComponentProvider.AddBaseTypeComponent(CoreComponent.EntityDataComponent());
            ComponentProvider.AddBaseTypeComponent(CoreComponent.SceneComponent());
            ComponentProvider.AddBaseTypeComponent(CoreComponent.LogicComponent());
            ComponentProvider.AddBaseTypeComponent(CoreComponent.LogicStateComponent());
            ComponentProvider.AddBaseTypeComponent(CoreComponent.DrawableComponent());
            ComponentProvider.AddBaseTypeComponent(CoreComponent.GameComponent());
            ComponentProvider.AddBaseTypeComponent(CoreComponent.WindowComponent());
            ComponentProvider.AddBaseTypeComponent(CoreComponent.DrawStackComponent());
        }

        public override void Uninitializer()
        {
            // Properties
            foreach (var type in new[] { typeof(Vec2), typeof(Vec2i), typeof(Color), typeof(TypeOEngine.Typedeaf.Core.Engine.Contents.Content) })
                PropertyModel.Unregister(type);
            PropertyModel.Unregister(typeof(TypeOEngine.Typedeaf.Core.Entities.Drawables.AnimationClip));

            CreateComponentTypeCommand.Dispose();
            CreateEntityTypeCommand.Dispose();
            CreateSceneTypeCommand.Dispose();
            CreateDrawableTypeCommand.Dispose();
            DeleteComponentTypeCommand.Dispose();
            EditComponentTypeCommand.Dispose();
            ChangeComponentIconCommand.Dispose();
            SetStartSceneCommand.Dispose();
            AddNodeCommand.Dispose();
            RemoveNodeCommand.Dispose();
            ComponentMoveCommand.Dispose();
            RestoreNodeCommand.Dispose();
            TogglePublicNodeCommand.Dispose();
            ChangePropertyCommand.Dispose();
            SetEntityDataTemplateCommand.Dispose();
            AddCustomPropertyCommand.Dispose();
            EditCustomPropertyCommand.Dispose();
            RemoveCustomPropertyCommand.Dispose();
            OpenComponentCommand.Dispose();
            CloseComponentCommand.Dispose();
            OpenInExternalCommand.Dispose();
            TeleportToSelectionCommand.Dispose();
            ResetViewCommand.Dispose();
            DuplicateNodeCommand.Dispose();
            CopyNodeCommand.Dispose();
            PasteNodeCommand.Dispose();

            // Internal Models
            Resources.Remove("TypeDCoreProjectModel");
            Resources.Remove("TypeDCoreRestoreModel");
            Resources.Remove("EditorToolModel");
            SettingModel.RemoveContext<ComponentCreationSettingContext>();
            SettingModel.RemoveContext<PropertyCreationSettingContext>();

            // Hooks
            Hooks.RemoveHook<ProjectCreateHook>();
            Hooks.RemoveHook<InitUIHook>();
            Hooks.RemoveHook<ComponentTypeBrowserContextMenuOpenedHook>();
            Hooks.RemoveHook<ComponentContextMenuHook>();
            Hooks.RemoveHook<OptionsHook>();
            Hooks.RemoveHook<ExtractPropertiesHook>();
            Hooks.RemoveHook<PropertyChangedHook>(ContentPropertyChanged);
            Hooks.RemoveHook<NodeClipboardPositionHook>(PositionPastedNode);
            Hooks.RemoveHook<CreateComponentDialogHook>(CreateComponentDialogRequested);
            Hooks.RemoveHook<AddCustomPropertyDialogHook>(AddCustomPropertyDialogRequested);
            Hooks.RemoveHook<PropertyContextMenuHook>(PropertyContextMenuRequested);
            Hooks.RemoveHook<EventGraphPayloadPropertyHook>(ConfigureLogicStatesPayload);

            // Settings

            // Viewers
            PanelModel.DetachPanel("typed_viewer");
            PanelModel.DetachPanel("typed_content");
            PanelModel.DetachPanel("typed_data");
            DataPanel.Dispose();
            PanelModel.DetachPanel("typed_graph");
            GraphPanel.Dispose();
            PanelModel.DetachPanel("typed_timeline");
            TimelinePanel.Dispose();
            EntityDataTemplates.Dispose();
            PanelModel.RemoveViewer<ConsoleViewer>();

            // Data
            ComponentProvider.RemoveBaseTypeComponent(CoreComponent.EntityComponent());
            ComponentProvider.RemoveBaseTypeComponent(CoreComponent.EntityDataComponent());
            ComponentProvider.RemoveBaseTypeComponent(CoreComponent.SceneComponent());
            ComponentProvider.RemoveBaseTypeComponent(CoreComponent.LogicComponent());
            ComponentProvider.RemoveBaseTypeComponent(CoreComponent.LogicStateComponent());
            ComponentProvider.RemoveBaseTypeComponent(CoreComponent.DrawableComponent());
            ComponentProvider.RemoveBaseTypeComponent(CoreComponent.GameComponent());
            ComponentProvider.RemoveBaseTypeComponent(CoreComponent.WindowComponent());
            ComponentProvider.RemoveBaseTypeComponent(CoreComponent.DrawStackComponent());
        }

        // Events
        internal void ConfigureLogicStatesPayload(EventGraphPayloadPropertyHook hook)
        {
            if (!ReferenceEquals(hook.Project, Project) || hook.EventType != typeof(LogicStatesEvent)
                || hook.Property.Name != nameof(LogicStatesEvent.States) || hook.Target?.IsBasedOn(typeof(Logic)) != true)
                return;
            var states = hook.Target.Children
                .Where(child => !child.Removed && child.IsBasedOn(typeof(LogicStateDefinition))).ToList();
            if (states.Any(state => string.IsNullOrWhiteSpace(state.ID))
                || states.Select(state => state.ID).Distinct(StringComparer.Ordinal).Count() != states.Count)
                throw new InvalidOperationException("Logic states must have unique, nonempty identifiers.");
            var labels = states.ToDictionary(state => state.ID, state => string.IsNullOrWhiteSpace(state.Name) ? state.ID : state.Name,
                StringComparer.Ordinal);
            foreach (var group in labels.GroupBy(pair => pair.Value, StringComparer.Ordinal).Where(group => group.Count() > 1).ToList())
                foreach (var pair in group.ToList()) labels[pair.Key] = $"{pair.Value} ({pair.Key})";
            hook.Property.DynamicOptions = _ => labels.Keys;
            hook.Property.DynamicOptionLabel = (_, id) => labels.GetValueOrDefault(id, id);
        }

        void CreateComponentDialogRequested(CreateComponentDialogHook hook)
        {
            var baseType = hook.BaseComponent?.RootBaseComponent.FullName;
            if (hook.Project != Project || hook.Result != null ||
                (baseType != null && baseType != typeof(TypeOEngine.Typedeaf.Core.Entities.Entity).FullName &&
                 baseType != typeof(TypeOEngine.Typedeaf.Core.Entities.EntityData).FullName &&
                 baseType != typeof(TypeOEngine.Typedeaf.Core.Entities.Drawables.Drawable).FullName &&
                 baseType != typeof(TypeOEngine.Typedeaf.Core.Scene).FullName))
                return;
            hook.Result = ShowComponentCreationDialog(hook);
        }

        async Task<ComponentCreationOptions> ShowComponentCreationDialog(CreateComponentDialogHook hook)
        {
            var remembered = SettingModel.GetContext<ComponentCreationSettingContext>(SettingLevel.User);
            var dialog = new CreateComponentTypeDialog(hook.Project, hook.ComponentNamespace, hook.BaseComponent,
                ComponentProvider.GetBaseTypeComponents(), remembered);
            if (await dialog.ShowDialog<bool>(TypeD.ViewModel.ViewModelBase.MainWindow) != true)
                return null;
            var viewModel = dialog.ViewModel;
            return new ComponentCreationOptions
            {
                Name = viewModel.ComponentName,
                Namespace = viewModel.FullNamespace,
                ParentComponent = viewModel.ParentComponent,
                BaseType = viewModel.ComponentBaseType,
                Icon = viewModel.IconName,
                Updatable = viewModel.IsEntity && viewModel.ComponentUpdatable,
                Drawable = viewModel.IsEntity && viewModel.ComponentDrawable,
                RememberFields = viewModel.RememberFields,
                CustomProperties = viewModel.CustomProperties.Select(property => new CustomProperty(property)).ToList(),
                PropertyPreference = viewModel.PropertyPreference
            };
        }

        void AddCustomPropertyDialogRequested(AddCustomPropertyDialogHook hook)
        {
            if (hook.Result == null)
                hook.Result = ShowCustomPropertyDialog(hook);
        }

        void PropertyContextMenuRequested(PropertyContextMenuHook hook)
        {
            var parameter = new ChangePropertyCommandData
            {
                Project = hook.Project,
                Component = hook.Component,
                Property = hook.Property
            };
            if (EditCustomPropertyCommand.CanExecute(parameter))
                hook.Menu.Items.Add(new MenuItem("Edit _Property",
                    _ => EditorCommandRegistry.Execute("component.edit-custom-property", parameter)));
            if (RemoveCustomPropertyCommand.CanExecute(parameter))
                hook.Menu.Items.Add(new MenuItem("Remove _Property",
                    _ => EditorCommandRegistry.Execute("component.remove-custom-property", parameter)));
        }

        async Task<(CustomProperty Property, Type Type, bool RememberFields)?> ShowCustomPropertyDialog(AddCustomPropertyDialogHook hook)
        {
            var components = ComponentProvider.ListAll(Project)
                .Concat(ComponentProvider.GetBaseTypeComponents())
                .Concat(new[] { NodeSelectionModel.OpenedComponent, NodeSelectionModel.SelectedNode, NodeSelectionModel.SelectedComponentType })
                .Where(component => component != null);
            var settings = SettingModel.GetContext<PropertyCreationSettingContext>(SettingLevel.User);
            var dialog = new AddCustomPropertyDialog(hook.Definitions, hook.TakenNames, components, null, settings);
            return await dialog.ShowDialog<bool>(TypeD.ViewModel.ViewModelBase.MainWindow) == true
                ? (dialog.ViewModel.Build(), dialog.ViewModel.SelectedType.Type, dialog.ViewModel.RememberFields) : null;
        }

        void PositionPastedNode(NodeClipboardPositionHook hook)
        {
            var property = hook.Node.Properties.FirstOrDefault(property => property.Name == "Position" &&
                property.Type == typeof(Vec2) && !property.ReadOnly);
            if (property == null)
                return;

            var hit = new ViewerHitTestHook { Project = hook.Project, Target = hook.Parent };
            Hooks.Shoot(hit);
            var origin = Vec2.Zero;
            if (hit.TargetFound)
            {
                origin = new Vec2(hit.OriginX, hit.OriginY);
            }
            else
            {
                for (var ancestor = hook.Parent; ancestor != null; ancestor = ancestor.ParentComponent)
                {
                    if (ancestor.Properties.FirstOrDefault(property => property.Name == "Position")?.Value is Vec2 offset)
                        origin += offset;
                }
            }
            property.Value = new Vec2(hook.X, hook.Y) - origin;
        }

        void ProjectCreate(ProjectCreateHook hook)
        {
            var game = ComponentProvider.Create(
                hook.Project,
                $"{hook.Project.ProjectName}Game",
                hook.Project.ProjectName,
                CoreComponent.GameComponent()
            );
            ComponentModel.Add(hook.Project, game.Component, CoreComponent.WindowComponent());
            var scene = ComponentProvider.Create(
                hook.Project,
                "StartScene",
                $"{hook.Project.ProjectName}.Scenes",
                CoreComponent.SceneComponent()
            );

            ComponentModel.Add(hook.Project, game.Component, scene.Component);
            TypeDCoreProjectModel.SetStartScene(hook.Project, scene.Component);
        }

        void InitUI(InitUIHook hook)
        {
            AddToolbarTool(hook, "Select", EditorTool.Selection, "M5,3 L5,19 L9.5,15 L12.5,21 L15,20 L12,14 L18,14 Z");
            AddToolbarTool(hook, "Move", EditorTool.Move, "M12,2 L16,6 L13,6 L13,11 L18,11 L18,8 L22,12 L18,16 L18,13 L13,13 L13,18 L16,18 L12,22 L8,18 L11,18 L11,13 L6,13 L6,16 L2,12 L6,8 L6,11 L11,11 L11,6 L8,6 Z");
            AddToolbarTool(hook, "Resize", EditorTool.Resize, "M14,3 L21,3 L21,10 L18.5,7.5 L7.5,18.5 L10,21 L3,21 L3,14 L5.5,16.5 L16.5,5.5 Z");
            AddToolbarTool(hook, "Rotate", EditorTool.Rotate, "M8.45 5.55L13 1V4C17.41 4 21 7.59 21 12C21 16.41 17.41 20 13 20C8.59 20 5 16.41 5 12H7C7 15.31 9.69 18 13 18C16.31 18 19 15.31 19 12C19 8.69 16.31 6 13 6V9L8.45 5.55Z");
            AddToolbarTool(hook, "Origin", EditorTool.Origin, "M12,3 C6.48,3 2,7.48 2,13 C2,18.52 6.48,23 12,23 C17.52,23 22,18.52 22,13 C22,7.48 17.52,3 12,3 M12,5 L12,21 M3,13 L21,13");
            AddBoundingBoxToolbarToggle(hook);
            hook.Toolbar.Add("Graph", new ToolbarItem
            {
                Name = "Graph",
                CreateControl = GraphPanel.CreateToolbarControl
            });
            hook.Toolbar.Add("Animation Control", new ToolbarItem
            {
                Name = "Animation Control",
                CreateControl = TimelinePanel.CreateToolbarControl
            });
            hook.Toolbar.Add("Animation Timeline", new ToolbarItem
            {
                Name = "Animation Timeline",
                CreateControl = TimelinePanel.CreateTimelineToolbarControl
            });

            hook.Menu.Items.Add(
                new MenuItem() {
                    Name = "_Project",
                    Items = new List<MenuItem>()
                    {
                        new MenuItem()
                        {
                            Name = "_Open Component",
                            ClickParameter = "LoadedProject",
                            Click = (param) =>
                            {
                                EditorCommandRegistry.Execute("component.open", new OpenComponentCommandData() { Project = param as Project});
                            }
                        },
                        new MenuItem()
                        {
                            Name = "_Create Component",
                            ClickParameter = "LoadedProject",
                            Click = (param) =>
                            {
                                EditorCommandRegistry.Execute("component.create", new CreateComponentCommandData(param as Project, null));
                            }
                        },
                        new MenuItem()
                        {
                            Name = "Open _Project in...",
                            Items = new List<MenuItem>()
                            {
                                new MenuItem()
                                {
                                    Name = "_Explorer",
                                    ClickParameter = "LoadedProject",
                                    Click = (param) =>
                                    {
                                        var project = param as Project;
                                        EditorCommandRegistry.Execute("project.open-in-folder", new OpenInExternalCommandData(project.Location, OpenInExternalCommandData.CommandAction.OpenInFolder));
                                    }
                                },
                                new MenuItem()
                                {
                                    Name = "E_xternal Editor",
                                    ClickParameter = "LoadedProject",
                                    Click = (param) =>
                                    {
                                        var project = param as Project;
                                        EditorCommandRegistry.Execute("project.open-in-editor", new OpenInExternalCommandData(project.Location, OpenInExternalCommandData.CommandAction.OpenInEditor));
                                    }
                                }
                            }
                        }
                    }
                }
            );
        }

        void AddToolbarTool(InitUIHook hook, string name, EditorTool tool, string iconData)
        {
            hook.Toolbar.Add("Tools", new ToolbarItem()
            {
                Name = name,
                ToolTip = tool == EditorTool.Resize ? "Resize (hold Shift for uniform scaling)" : name,
                IconData = iconData,
                IsToggle = true,
                IsChecked = () => EditorToolModel.ActiveTool == tool,
                Click = _ => EditorToolModel.ActiveTool = tool
            });
        }

        void AddBoundingBoxToolbarToggle(InitUIHook hook)
        {
            hook.Toolbar.Add("View", new ToolbarItem()
            {
                Name = "Bounding Boxes",
                ToolTip = "Show or hide bounding boxes",
                IconData = "M4,4 L20,4 L20,20 L4,20 Z M8,8 L16,8 L16,16 L8,16 Z",
                IsToggle = true,
                IsChecked = () => EditorToolModel.ShowBoundingBoxes,
                Click = _ =>
                {
                    var viewerSettingContext = SettingModel.GetContext<ViewerSettingContext>();
                    viewerSettingContext.ShowBoundingBoxes.Value = !EditorToolModel.ShowBoundingBoxes;
                    SettingModel.SetContext(viewerSettingContext);
                    ApplyViewerDisplaySettings();
                }
            });
            hook.Toolbar.Add("View", new ToolbarItem()
            {
                Name = "Snap to Alignment",
                ToolTip = "Snap bounding boxes to the alignment of other components while moving and resizing",
                IconData = "M3,3 L3,21 M12,3 L12,21 M21,3 L21,21 M6,8 L18,8 L18,16 L6,16 Z",
                IsToggle = true,
                IsChecked = () => EditorToolModel.SnapToAlignment,
                Click = _ =>
                {
                    var viewerSettingContext = SettingModel.GetContext<ViewerSettingContext>();
                    viewerSettingContext.SnapToAlignment.Value = !EditorToolModel.SnapToAlignment;
                    SettingModel.SetContext(viewerSettingContext);
                    ApplyViewerDisplaySettings();
                }
            });
        }

        // The viewer overlays read the display state from the tool model each frame instead of merging setting contexts
        void ApplyViewerDisplaySettings()
        {
            var context = SettingModel.GetContext<ViewerSettingContext>();
            EditorToolModel.ShowBoundingBoxes = context.ShowBoundingBoxes.Value;
            EditorToolModel.SnapToAlignment = context.SnapToAlignment.Value;
            EditorToolModel.BoundingBoxDisplayMode = context.BoundingBoxDisplay.Value;
            EditorToolModel.SelectedBoundingBoxColor = context.SelectedBoundingBoxColor.Value;
            EditorToolModel.UnselectedBoundingBoxColor = context.UnselectedBoundingBoxColor.Value;
            EditorToolModel.ParentBoundingBoxColor = context.ParentBoundingBoxColor.Value;
            EditorToolModel.ChildBoundingBoxColor = context.ChildBoundingBoxColor.Value;
        }

        void ComponentTypeBrowserContextMenuOpened(ComponentTypeBrowserContextMenuOpenedHook hook)
        {
            hook.Menu.Items.Add(
                new MenuItem()
                {
                    Name = "_Create Component",
                    ClickParameter = "LoadedProject",
                    Click = (param) =>
                    {
                        string componentNamespace = null;
                        if (hook.Node != null)
                        {
                            Func<Node, string> getParentName = null;
                            getParentName = node =>
                            {
                                var parent = node.Parent != null ? getParentName(node.Parent) : "";
                                return node.Nodes.Count != 0
                                    ? (parent == "" ? node.Name : $"{parent}.{node.Name}") : parent;
                            };
                            componentNamespace = getParentName(hook.Node);
                        }
                        EditorCommandRegistry.Execute("component.create", new CreateComponentCommandData(param as Project, componentNamespace));
                    }
                }
            );
            if(hook.Node != null && hook.Node.Item is Component)
            {
                var component = hook.Node.Item as Component;

                hook.Menu.Items.Add(new MenuItem { IsSeparator = true });
                var root = component.RootBaseComponent.FullName;
                if (root == typeof(TypeOEngine.Typedeaf.Core.Entities.Entity).FullName ||
                    root == typeof(TypeOEngine.Typedeaf.Core.Entities.EntityData).FullName ||
                    root == typeof(TypeOEngine.Typedeaf.Core.Scene).FullName ||
                    root == typeof(TypeOEngine.Typedeaf.Core.Entities.Drawables.Drawable).FullName)
                {
                    hook.Menu.Items.Add(new MenuItem
                    {
                        Name = "Create _Derived Component",
                        ClickParameter = "LoadedProject",
                        Click = param => EditorCommandRegistry.Execute("component.create",
                            new CreateComponentCommandData(param as Project, component.Namespace, component))
                    });
                }
                if(!ComponentModel.IsOfType(component, typeof(Game)))
                {
                    hook.Menu.Items.Add(
                        new MenuItem()
                        {
                            Name = "_Delete Component",
                            ClickParameter = "LoadedProject",
                            Click = (param) =>
                            {
                                EditorCommandRegistry.Execute("component.delete-type", new ComponentCommandData() { Component = component, Project = param as Project });
                            }
                        }
                    );
                    hook.Menu.Items.Add(
                        new MenuItem()
                        {
                            Name = "_Edit Component...",
                            ClickParameter = "LoadedProject",
                            Click = (param) =>
                            {
                                EditorCommandRegistry.Execute("component.edit-type", new ComponentCommandData() { Component = component, Project = param as Project });
                            }
                        }
                    );
                }
                if (!component.ReadOnly)
                {
                    hook.Menu.Items.Add(
                        new MenuItem()
                        {
                            Name = "Change _Icon...",
                            ClickParameter = "LoadedProject",
                            Click = (param) =>
                            {
                                EditorCommandRegistry.Execute("component.change-icon", new ComponentCommandData() { Component = component, Project = param as Project });
                            }
                        }
                    );
                }
                if (ComponentModel.IsOfType(component, typeof(Scene)))
                {
                    hook.Menu.Items.Add(
                       new MenuItem()
                       {
                           Name = "_Set Start Scene",
                           ClickParameter = "LoadedProject",
                           Click = (param) =>
                           {
                               EditorCommandRegistry.Execute("component.set-start-scene", new ComponentCommandData() { Component = component, Project = param as Project });
                           }
                       }
                   );
                }

                hook.Menu.Items.Add(new MenuItem { IsSeparator = true });
                hook.Menu.Items.AddRange(new List<MenuItem>()
                {
                    new MenuItem()
                    {
                        Name = "_Open Component in...",
                        Items = new List<MenuItem>()
                        {
                            new MenuItem()
                            {
                                Name = "_Explorer",
                                ClickParameter = "LoadedProject",
                                Click = (param) =>
                                {
                                    var path = ComponentProvider.GetPath(param as Project, component);
                                    EditorCommandRegistry.Execute("project.open-in-folder", new OpenInExternalCommandData(path, OpenInExternalCommandData.CommandAction.OpenInFolder));
                                }
                            },
                            new MenuItem()
                            {
                                Name = "E_xternal Editor",
                                ClickParameter = "LoadedProject",
                                Click = (param) =>
                                {
                                    var path = ComponentProvider.GetPath(param as Project, component);
                                    EditorCommandRegistry.Execute("project.open-in-editor", new OpenInExternalCommandData(path, OpenInExternalCommandData.CommandAction.OpenInEditor));
                                }
                            }
                        }
                    },
                    new MenuItem()
                    {
                        Name = "O_pen Code in...",
                        Items = new List<MenuItem>()
                        {
                            new MenuItem()
                            {
                                Name = "_Explorer",
                                ClickParameter = "LoadedProject",
                                Click = (param) =>
                                {
                                    var path = component.Template.Code.FilePath();
                                    EditorCommandRegistry.Execute("project.open-in-folder", new OpenInExternalCommandData(path, OpenInExternalCommandData.CommandAction.OpenInFolder));
                                }
                            },
                            new MenuItem()
                            {
                                Name = "E_xternal Editor",
                                ClickParameter = "LoadedProject",
                                Click = (param) =>
                                {
                                    var path = component.Template.Code.FilePath();
                                    EditorCommandRegistry.Execute("project.open-in-editor", new OpenInExternalCommandData(path, OpenInExternalCommandData.CommandAction.OpenInEditor));
                                }
                            }
                        }
                    }
                });
            }
        }

        void ComponentContextMenuOpened(ComponentContextMenuHook hook)
        {
            var clipboard = Resources.Get<INodeClipboardModel>();
            var clipboardItems = new List<MenuItem>();
            var clipboardData = new NodeClipboardCommandData
            {
                Project = hook.Project,
                Node = hook is ViewerComponentContextMenuHook
                    ? hook.SelectedComponent ?? hook.OpenedComponent
                    : hook.SelectedComponent ?? NodeSelectionModel.SelectedNode ?? hook.OpenedComponent,
                WorldPosition = hook is ViewerComponentContextMenuHook viewer ? (viewer.Position.X, viewer.Position.Y) : null
            };
            if (hook.SelectedComponent != null)
            {
                clipboardItems.Add(new MenuItem("_Duplicate Node", _ => EditorCommandRegistry.Execute("node.duplicate", clipboardData))
                {
                    IsEnabled = clipboard.CanDuplicate(clipboardData)
                });
                clipboardItems.Add(new MenuItem("_Copy Node", _ => EditorCommandRegistry.Execute("node.copy", clipboardData))
                {
                    IsEnabled = clipboard.CanCopy(clipboardData)
                });
            }
            clipboardItems.Add(new MenuItem("_Paste Node", _ => EditorCommandRegistry.Execute("node.paste", clipboardData))
            {
                IsEnabled = clipboard.CanPaste(clipboardData)
            });
            if (hook.OpenedComponent != null)
            {
                hook.Menu.Items.Add(new MenuItem("_Open Component", _ => EditorCommandRegistry.Execute("component.open",
                    new OpenComponentCommandData { Project = hook.Project })));
            }

            if (hook.OpenedComponent == null)
            {
                hook.Menu.Items.AddRange(new List<MenuItem>()
                {
                    new MenuItem()
                    {
                        Name = "_Open Component",
                        ClickParameter = "LoadedProject",
                        Click = (param) => {
                            EditorCommandRegistry.Execute("component.open", new OpenComponentCommandData() { Project = param as Project });
                        }
                    },
                    new MenuItem()
                    {
                        Name = "_Create Component",
                        ClickParameter = "LoadedProject",
                        Click = (param) =>
                        {
                            EditorCommandRegistry.Execute("component.create", new CreateComponentCommandData(param as Project, null));
                        }
                    }
                });

                hook.Menu.Items.Add(new MenuItem { IsSeparator = true });
                hook.Menu.Items.AddRange(clipboardItems);
                return;
            }

            hook.Menu.Items.Add(new MenuItem { IsSeparator = true });
            hook.Menu.Items.AddRange(clipboardItems);
            hook.Menu.Items.Add(new MenuItem { IsSeparator = true });
            var teleportTarget = hook.SelectedComponent;
            hook.Menu.Items.Add(
                new MenuItem()
                {
                    Name = "_Teleport to selection",
                    ClickParameter = "LoadedProject",
                    Click = (param) =>
                    {
                        EditorCommandRegistry.Execute(TeleportToSelectionCommand.Id, new ViewerCameraCommandData { Project = param as Project ?? hook.Project, Component = teleportTarget });
                    }
                }
            );

            var sceneNode = hook.SelectedComponent;
            if (sceneNode?.ParentComponent != null
                && ComponentModel.IsOfType(sceneNode, typeof(Scene))
                && ComponentModel.IsOfType(sceneNode.ParentComponent, typeof(Game)))
            {
                hook.Menu.Items.Add(
                    new MenuItem()
                    {
                        Name = "_Set Start Scene",
                        ClickParameter = "LoadedProject",
                        Click = (param) =>
                        {
                            EditorCommandRegistry.Execute("component.set-start-scene", new ComponentCommandData() { Component = sceneNode, Project = param as Project ?? hook.Project });
                        }
                    }
                );
            }

            hook.Menu.Items.Add(new MenuItem { IsSeparator = true });
            var addTarget = hook.SelectedComponent ?? hook.OpenedComponent;
            if (addTarget != null && !addTarget.ReadOnly && !addTarget.Removed && addTarget.Template?.CanHaveChildren != false)
            {
                hook.Menu.Items.Add(
                    new MenuItem()
                    {
                        Name = "_Add Child Node",
                        ClickParameter = "LoadedProject",
                        Click = (param) =>
                        {
                            EditorCommandRegistry.Execute("node.add-child", new AddNodeCommandData
                            {
                                Project = param as Project ?? hook.Project,
                                Node = addTarget
                            });
                        }
                    }
                );
            }

            var propertyTarget = hook.SelectedComponent ?? hook.OpenedComponent;
            var dataCommand = new ComponentCommandData { Project = hook.Project, Component = propertyTarget };
            if (SetEntityDataTemplateCommand.CanExecute(dataCommand))
            {
                hook.Menu.Items.Add(new MenuItem("Set EntityData _Template...", _ =>
                    EditorCommandRegistry.Execute("entity-data.set-template", dataCommand)));
                if (!string.IsNullOrEmpty(EntityDataTemplateModel.LinkId(propertyTarget)))
                    hook.Menu.Items.Add(new MenuItem("_Unlink EntityData Template", _ =>
                        SetEntityDataTemplateCommand.Unlink(propertyTarget)));
            }
            if (propertyTarget != null && !propertyTarget.ReadOnly && !propertyTarget.Removed)
            {
                var componentCommandData = new ComponentCommandData { Project = Project, Component = propertyTarget };
                if (AddCustomPropertyCommand.CanExecute(componentCommandData))
                {
                    hook.Menu.Items.Add(
                        new MenuItem()
                        {
                            Name = "Add Propert_y",
                            ClickParameter = "LoadedProject",
                            Click = (param) =>
                            {
                                EditorCommandRegistry.Execute("component.add-property", componentCommandData);
                            }
                        }
                    );
                }
            }

            var contextSelection = NodeSelectionModel.SelectedNodes.Count > 0
                ? NodeSelectionModel.SelectedNodes
                : (hook.SelectedComponent != null ? new[] { hook.SelectedComponent } : System.Array.Empty<Component>());
            if (contextSelection.Any(node => node != hook.OpenedComponent && !node.Removed))
            {
                hook.Menu.Items.Add(
                    new MenuItem()
                    {
                        Name = "_Remove Node",
                        ClickParameter = "LoadedProject",
                        Click = (param) =>
                        {
                            EditorCommandRegistry.Execute("node.remove", new RemoveNodeCommandData { Project = param as Project });
                        }
                    }
                );
            }

            if (contextSelection.Any(node => node.Removed))
            {
                hook.Menu.Items.Add(
                    new MenuItem()
                    {
                        Name = "_Restore deleted Node",
                        ClickParameter = "LoadedProject",
                        Click = (param) =>
                        {
                            EditorCommandRegistry.Execute("node.restore", new RemoveNodeCommandData { Project = param as Project });
                        }
                    }
                );
            }

            var publicTargets = contextSelection.Where(node => node.CanTogglePublic).ToList();
            if (publicTargets.Count > 0)
            {
                hook.Menu.Items.Add(
                    new MenuItem()
                    {
                        Name = publicTargets.Any(node => !node.Public) ? "Make _Public" : "Make Pro_tected",
                        ClickParameter = "LoadedProject",
                        Click = (param) =>
                        {
                            EditorCommandRegistry.Execute("node.toggle-public", new RemoveNodeCommandData { Project = param as Project });
                        }
                    }
                );
            }

            hook.Menu.Items.Add(new MenuItem { IsSeparator = true });
            hook.Menu.Items.AddRange(new List<MenuItem>()
            {
                new MenuItem()
                {
                    Name = "_Open Component in...",
                    Items = new List<MenuItem>()
                    {
                        new MenuItem()
                        {
                            Name = "_Explorer",
                            ClickParameter = "LoadedProject",
                            Click = (param) =>
                            {
                                var path = ComponentProvider.GetPath(param as Project, hook.SelectedComponent == null ? hook.OpenedComponent : hook.SelectedComponent);
                                EditorCommandRegistry.Execute("project.open-in-folder", new OpenInExternalCommandData(path, OpenInExternalCommandData.CommandAction.OpenInFolder));
                            }
                        },
                        new MenuItem()
                        {
                            Name = "E_xternal Editor",
                            ClickParameter = "LoadedProject",
                            Click = (param) =>
                            {
                                var path = ComponentProvider.GetPath(param as Project, hook.SelectedComponent == null ? hook.OpenedComponent : hook.SelectedComponent);
                                EditorCommandRegistry.Execute("project.open-in-editor", new OpenInExternalCommandData(path, OpenInExternalCommandData.CommandAction.OpenInEditor));
                            }
                        }
                    }
                },
                new MenuItem()
                {
                    Name = "O_pen Code in...",
                    Items = new List<MenuItem>()
                    {
                        new MenuItem()
                        {
                            Name = "_Explorer",
                            ClickParameter = "LoadedProject",
                            Click = (param) =>
                            {
                                var path = hook.SelectedComponent == null ? hook.OpenedComponent.Template.Code.FilePath() : hook.SelectedComponent.Template.Code.FilePath();
                                EditorCommandRegistry.Execute("project.open-in-folder", new OpenInExternalCommandData(path, OpenInExternalCommandData.CommandAction.OpenInFolder));
                            }
                        },
                        new MenuItem()
                        {
                            Name = "E_xternal Editor",
                            ClickParameter = "LoadedProject",
                            Click = (param) =>
                            {
                                var path = hook.SelectedComponent == null ? hook.OpenedComponent.Template.Code.FilePath() : hook.SelectedComponent.Template.Code.FilePath();
                                EditorCommandRegistry.Execute("project.open-in-editor", new OpenInExternalCommandData(path, OpenInExternalCommandData.CommandAction.OpenInEditor));
                            }
                        }
                    }
                }
            });

            hook.Menu.Items.Add(
                new MenuItem()
                {
                    Name = "_Close",
                    IsLast = true,
                    ClickParameter = "LoadedProject",
                    Click = (param) =>
                    {
                        EditorCommandRegistry.Execute("component.close", new CloseComponentCommandData() { Project = param as Project, Component = hook.OpenedComponent });
                    }
                }
            );
        }

        void OptionsWindowOpened(OptionsHook hook)
        {
            var mainWindowSettingContext = SettingModel.GetContext<MainWindowSettingContext>(hook.Level);
            var viewerSettingContext = SettingModel.GetContext<ViewerSettingContext>(hook.Level);
            var outputSettingContext = SettingModel.GetContext<OutputSettingContext>(hook.Level);

            SettingItem GameLogColorItem(string level, Setting<Color> setting)
            {
                return new SettingItem($"{level} Log Color", $"Color of {level} lines in the game log output.", setting, (value) => {
                    setting.Value = (Color)value;
                    SettingModel.SetContext(outputSettingContext);
                    ApplyGameLogColors(SettingModel.GetContext<OutputSettingContext>());
                }, "Output");
            }

            SettingItem BoundingBoxColorItem(string title, string description, Setting<Color> setting)
            {
                return new SettingItem(title, description, setting, (value) => {
                    setting.Value = (Color)value;
                    SettingModel.SetContext(viewerSettingContext);
                    ApplyViewerDisplaySettings();
                }, "Viewer");
            }

            hook.Items.AddRange(new List<SettingItem>()
            { 
                new SettingItem("External Editor", "Command to run when opening files in external editor, can insert value {path} that points to the file", mainWindowSettingContext.ExternalEditor, (value) => {
                    mainWindowSettingContext.ExternalEditor.Value = value as string;
                    SettingModel.SetContext(mainWindowSettingContext);
                }, "General"),
                new SettingItem("Viewer", "Sets the Type Fullname for the Viewer to use for Components", mainWindowSettingContext.ViewerType, (value) => {
                    var viewerType = value as string;
                    if(PanelModel.ListViewers().Contains(viewerType))
                    {
                        mainWindowSettingContext.ViewerType.Value = viewerType;
                        SettingModel.SetContext(mainWindowSettingContext);
                    }
                }, "Viewer"),
                new SettingItem("Viewer Clear Color", "Background color of the editor scene.", viewerSettingContext.ClearColor, (value) => {
                    viewerSettingContext.ClearColor.Value = (Color)value;
                    SettingModel.SetContext(viewerSettingContext);
                    Hooks.Shoot(new ViewerClearColorChangedHook {
                        Color = SettingModel.GetContext<ViewerSettingContext>().ClearColor.Value
                    });
                }, "Viewer"),
                new SettingItem("Shift Move Step", "Larger arrow-key step for move, resize and origin (units), and rotation (degrees), while holding Shift. Must be at least 1.", viewerSettingContext.ShiftMoveStep, (value) => {
                    if (value is not int step || step < 1)
                    {
                        Resources.Get<ILogModel>().Log("Shift Move Step must be at least 1.");
                        return;
                    }
                    viewerSettingContext.ShiftMoveStep.Value = step;
                    SettingModel.SetContext(viewerSettingContext);
                }, "Viewer"),
                new SettingItem("Show Bounding Boxes", "Draws the bounding boxes of nodes in the viewer. The bounding boxes of selected nodes are always drawn.", viewerSettingContext.ShowBoundingBoxes, (value) => {
                    viewerSettingContext.ShowBoundingBoxes.Value = (bool)value;
                    SettingModel.SetContext(viewerSettingContext);
                    ApplyViewerDisplaySettings();
                }, "Viewer"),
                new SettingItem("Bounding Box Display", "Which bounding boxes are drawn in the viewer: all, only selected, selected with parents, or selected with parents and children.", viewerSettingContext.BoundingBoxDisplay, (value) => {
                    viewerSettingContext.BoundingBoxDisplay.Value = (BoundingBoxDisplayMode)value;
                    SettingModel.SetContext(viewerSettingContext);
                    ApplyViewerDisplaySettings();
                }, "Viewer"),
                new SettingItem("Show Edit Outline", "Draws a colored outline around the viewer while a property is being edited.", viewerSettingContext.ShowEditOutline, (value) => {
                    viewerSettingContext.ShowEditOutline.Value = (bool)value;
                    SettingModel.SetContext(viewerSettingContext);
                    Hooks.Shoot(new ViewerEditOutlineChangedHook());
                }, "Viewer"),
                new SettingItem("Edit Outline Color", "Color of the outline drawn around the viewer while a property is being edited.", viewerSettingContext.EditOutlineColor, (value) => {
                    viewerSettingContext.EditOutlineColor.Value = (Color)value;
                    SettingModel.SetContext(viewerSettingContext);
                    Hooks.Shoot(new ViewerEditOutlineChangedHook());
                }, "Viewer"),
                BoundingBoxColorItem("Selected Bounding Box Color", "Color of the bounding boxes of selected nodes.", viewerSettingContext.SelectedBoundingBoxColor),
                BoundingBoxColorItem("Unselected Bounding Box Color", "Color of the bounding boxes of unselected nodes.", viewerSettingContext.UnselectedBoundingBoxColor),
                BoundingBoxColorItem("Parent Bounding Box Color", "Color of the bounding boxes of parents of selected nodes.", viewerSettingContext.ParentBoundingBoxColor),
                BoundingBoxColorItem("Child Bounding Box Color", "Color of the bounding boxes of children of selected nodes.", viewerSettingContext.ChildBoundingBoxColor),
                GameLogColorItem("Ludacris", outputSettingContext.LudacrisColor),
                GameLogColorItem("Debug", outputSettingContext.DebugColor),
                GameLogColorItem("Info", outputSettingContext.InfoColor),
                GameLogColorItem("Warning", outputSettingContext.WarningColor),
                GameLogColorItem("Error", outputSettingContext.ErrorColor),
                GameLogColorItem("Fatal", outputSettingContext.FatalColor)
            });
        }

        // The Output panel reads the colors as hex strings from the game log model, since it has no reference to the engine's Color type
        void ApplyGameLogColors(OutputSettingContext context)
        {
            GameLogModel.SetLevelColor(GameLogLevel.Ludacris, ToHex(context.LudacrisColor.Value));
            GameLogModel.SetLevelColor(GameLogLevel.Debug, ToHex(context.DebugColor.Value));
            GameLogModel.SetLevelColor(GameLogLevel.Info, ToHex(context.InfoColor.Value));
            GameLogModel.SetLevelColor(GameLogLevel.Warning, ToHex(context.WarningColor.Value));
            GameLogModel.SetLevelColor(GameLogLevel.Error, ToHex(context.ErrorColor.Value));
            GameLogModel.SetLevelColor(GameLogLevel.Fatal, ToHex(context.FatalColor.Value));
        }

        static string ToHex(Color color)
        {
            return $"#{color.R:X2}{color.G:X2}{color.B:X2}";
        }

        void ContentPropertyChanged(PropertyChangedHook hook)
        {
            if (hook.Property?.Type == null || PropertyModel.Get(hook.Property.Type) is not ContentPropertyDefinition definition)
                return;

            var path = hook.Property.Value as string;
            var request = new ContentLoadRequestedHook
            {
                Component = hook.Component,
                Property = hook.Property,
                Path = path,
                Association = definition.GetAssociation(path)
            };

            if (!Resources.Get<ICommandHistoryModel>().IsReplaying)
                request.Loaded = content => ContentLoaded(hook.Component, content);

            Hooks.Shoot(request);
        }

        void ContentLoaded(Component component, object content)
        {
            if (content is not TypeOEngine.Typedeaf.Core.Engine.Contents.Texture texture)
                return;

            var sizeProperty = component.Properties.FirstOrDefault(p => p.Name == "Size" && p.Type == typeof(Vec2));
            if (sizeProperty == null || sizeProperty.ReadOnly)
                return;

            var positionProperty = component.Properties.FirstOrDefault(p => p.Name == "Position" && p.Type == typeof(Vec2));
            if (positionProperty != null && !positionProperty.ReadOnly && ViewerDropHandler.PendingCenters.Remove(component, out var center))
            {
                // The node was dropped before its size was known, so center it now that the texture has loaded.
                positionProperty.Value = new Vec2((float)(center.X - texture.Size.X / 2.0), (float)(center.Y - texture.Size.Y / 2.0));
                Hooks.Shoot(new PropertyChangedHook { Component = component, Property = positionProperty });
            }

            var previousSize = sizeProperty.Value;
            var newSize = new Vec2(texture.Size.X, texture.Size.Y);
            if (Equals(previousSize, newSize))
                return;

            void Apply(object size)
            {
                sizeProperty.Value = size;
                Hooks.Shoot(new PropertyChangedHook { Component = component, Property = sizeProperty });
            }

            Apply(newSize);
            Resources.Get<ICommandHistoryModel>().AmendCurrent(() => Apply(previousSize), () => Apply(newSize));
        }

        private object GetDefaultValue(Type componentType, PropertyInfo property)
        {
            var definition = PropertyModel.Get(property.PropertyType);
            var referenceStored = definition != null && definition.ValueType != definition.Type;

            try
            {
                if (!referenceStored && !componentType.IsAbstract && property.CanRead)
                {
                    var instance = Activator.CreateInstance(componentType, true);
                    var value = property.GetValue(instance);
                    if (value != null)
                        return value;
                }
            }
            catch { }

            if (referenceStored)
                return null;

            return property.PropertyType.IsValueType || (!property.PropertyType.IsAbstract && property.PropertyType.GetConstructor(Type.EmptyTypes) != null)
                ? Activator.CreateInstance(property.PropertyType)
                : null;
        }

        public void ExtractProperties(ExtractPropertiesHook hook)
        {
            EntityDataTemplateModel.AddEditorProperty(hook);
            if (ComponentModel.IsOfType(hook.Component, typeof(Game)))
            {
                var startingScene = Property.CreateDynamicComboBox(
                    StartingScene.PropertyName,
                    game => StartingScene.Options(game));
                startingScene.Description = "The scene that is active when the game starts. Chosen among the scenes added to the game.";
                startingScene.Group = "Game";
                startingScene.DeclaringTypeName = typeof(Game).FullName;
                // Projects created before the property existed stored their start scene on the project.
                startingScene.Value = Project?.StartScene;
                hook.Properties.Add(startingScene);
            }

            var componentType = ComponentModel.GetType(hook.Component);
            for (var inherited = hook.Component.BaseInheritedComponent; componentType == null && inherited != null;
                inherited = inherited.BaseInheritedComponent)
                componentType = ComponentModel.GetType(inherited);
            if(componentType == null)
                return;
            foreach (var property in componentType.GetProperties())
            {
                if (hook.Component.IsRemovedCustomProperty(property.DeclaringType.FullName, property.Name))
                    continue;
                var declaring = hook.Component;
                while (declaring != null && declaring.FullName != property.DeclaringType.FullName)
                    declaring = declaring.BaseInheritedComponent;
                if (declaring?.CustomProperties.Any(custom => custom.Name == property.Name
                    && custom.Access != CustomPropertyAccess.Public) == true)
                    continue;

                var typeOPropertyAttribute = TypeOPropertyAttribute.Find(property);

                if (typeOPropertyAttribute != null)
                {
                    hook.Properties.Add(new Property()
                    {
                        Name = property.Name,
                        Description = typeOPropertyAttribute.Description,
                        Group = typeOPropertyAttribute.Group,
                        DeclaringTypeName = property.DeclaringType.FullName,
                        Type = property.PropertyType,
                        Value = typeOPropertyAttribute.DefaultValue ?? GetDefaultValue(componentType, property),
                        FromComponent = property.DeclaringType.FullName == hook.Component.FullName ? hook.Component : ComponentProvider.Load(Project, property.DeclaringType.FullName),
                        ReadOnly = (property.CanWrite && property.GetSetMethod(true).IsPublic) ? false : true
                    });
                }
            }
        }
    }
}
