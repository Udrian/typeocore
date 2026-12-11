using Avalonia.Controls;
using TypeD.Helpers;
using TypeDCore.Models.Data.Hooks;
using Avalonia.Threading;
using TypeD.Models.Data;
using TypeD.Models.Data.Hooks;
using TypeD.Models.Data.SettingContexts;
using TypeD.Models.Interfaces;
using TypeD.View.Viewer;
using TypeD.ViewModel;
using Avalonia.Input;
using TypeDCore.Models;
using TypeDCore.Models.Data.SettingContexts;
using TypeDCore.View.Panels;

namespace TypeDCore.ViewModel.Panels
{
    internal class ViewerViewModel : ViewModelBase
    {
        // Models
        IHookModel HookModel { get; set; }
        IPanelModel PanelModel { get; set; }
        ISettingModel SettingModel { get; set; }
        IEditorCommandRegistry EditorCommandRegistry { get; set; }
        IViewerCameraModel ViewerCameraModel { get; set; }
        ISimulationModel SimulationModel { get; set; }
        INodeSelectionModel NodeSelectionModel { get; set; }

        // Data
        ViewerPanel ViewerPanel { get; set; }
        Project Project { get; set; }
        /// <summary>
        /// The project displayed in the viewer, used as the click parameter of context menu items.
        /// </summary>
        public Project LoadedProject => Project;
        IViewer Viewer { get; set; }
        Component ComponentToReload { get; set; }
        bool IsBuildInProgress { get; set; }
        bool IsGameStopped { get; set; }
        (double X, double Y, double Zoom)? CameraToRestore { get; set; }
        string CameraComponent { get; set; }
        Button ZoomButton { get; set; }
        Border EditStatus { get; set; }
        Border EditOutline { get; set; }
        TextBlock EditStatusText { get; set; }
        Border ReadOnlyStatus { get; set; }
        Component DisplayedComponent { get; set; }
        IPropertyEditorModel PropertyEditorModel { get; set; }
        ViewerCamera AttachedCamera { get; set; }
        bool HooksAttached { get; set; }
        bool Reopening { get; set; }

        // Constructors
        public ViewerViewModel(Project project, ViewerPanel viewerPanel) : base(viewerPanel)
        {
            ViewerPanel = viewerPanel;
            Project = project;

            HookModel = ResourceModel.Get<IHookModel>();
            PanelModel = ResourceModel.Get<IPanelModel>();
            SettingModel = ResourceModel.Get<ISettingModel>();
            EditorCommandRegistry = ResourceModel.Get<IEditorCommandRegistry>();
            ViewerCameraModel = ResourceModel.Get<IViewerCameraModel>();
            SimulationModel = ResourceModel.Get<ISimulationModel>();
            NodeSelectionModel = ResourceModel.Get<INodeSelectionModel>();
            PropertyEditorModel = ResourceModel.Get<IPropertyEditorModel>();
            AttachHooks();
        }

        void AttachHooks()
        {
            if (HooksAttached)
                return;
            HooksAttached = true;
            if (SimulationModel != null)
                SimulationModel.ResetRequested += SimulationResetRequested;

            HookModel.AddHook<OpenComponentHook>(ComponentOpened);
            HookModel.AddHook<CloseComponentHook>(ComponentClosed);
            HookModel.AddHook<ComponentFocusHook>(ComponentFocus);
            HookModel.AddHook<BuildStatusChangedHook>(BuildStatusChanged);
            HookModel.AddHook<ViewerContextMenuRequestedHook>(ContextMenuRequested);
            HookModel.AddHook<GameStopHook>(GameStop);
            HookModel.AddHook<GameStartHook>(GameStart);
            HookModel.AddHook<PropertyEditorOpenedHook>(PropertyEditorOpened);
            HookModel.AddHook<PropertyEditorClosedHook>(PropertyEditorClosed);
            HookModel.AddHook<ViewerEditOutlineChangedHook>(EditOutlineChanged);
        }

        void PropertyEditorOpened(PropertyEditorOpenedHook hook) => UpdateEditStatus();
        void PropertyEditorClosed(PropertyEditorClosedHook hook) => UpdateEditStatus();
        void EditOutlineChanged(ViewerEditOutlineChangedHook hook) => UpdateEditStatus();

        // Functions
        void ContextMenuRequested(ViewerContextMenuRequestedHook hook)
        {
            if (hook.Project != Project || hook.Component == null)
                return;

            Dispatcher.UIThread.Post(() => ShowContextMenu(hook.Component));
        }

        void ShowContextMenu(Component component)
        {
            if (Viewer is not Control viewerControl)
                return;

            var menuHook = new ComponentContextMenuHook()
            {
                Menu = new TypeD.View.Menu(),
                Project = Project,
                OpenedComponent = Viewer.Component,
                SelectedComponent = component
            };
            HookModel.Shoot(menuHook);

            var contextMenu = new ContextMenu() { Placement = PlacementMode.Pointer };
            ViewHelper.InitContextMenu(contextMenu, menuHook.Menu, this);

            if (contextMenu.Items.Count > 0)
                contextMenu.Open(viewerControl);
        }

        public void Load()
        {
            AttachHooks();
            if (Viewer == null)
            {
                IsGameStopped = false;
                var setting = SettingModel.GetContext<MainWindowSettingContext>();

                Viewer = PanelModel.CreateViewer(Project, setting.ViewerType.Value);
                var viewerControl = Viewer as Control;
                if (viewerControl == null) return;
                Grid.SetRow(viewerControl, 1);
                ViewerPanel.ViewerHost.Children.Add(viewerControl);

                Viewer.Init();
                EnsureStatusBar();
                AttachCamera();
                UpdateEditStatus();
                if (DropHandler == null)
                    AttachDrop(viewerControl);

                if (Reopening)
                {
                    var component = NodeSelectionModel == null
                        ? ComponentToReload
                        : NodeSelectionModel.Project == Project ? NodeSelectionModel.OpenedComponent : null;
                    Reopening = false;
                    ComponentToReload = null;
                    DisplayedComponent = component;
                    if (component != null && !component.Removed)
                    {
                        if (CameraComponent != component.FullName)
                            Viewer.Camera?.Reset();
                        CameraComponent = component.FullName;
                        Viewer.Load(component);
                    }
                    UpdateEditStatus();
                }
            }
        }

        void AttachCamera()
        {
            DetachCamera();
            var camera = Viewer?.Camera;
            if (camera == null)
            {
                if (ZoomButton != null)
                    ZoomButton.IsVisible = false;
                return;
            }

            // The game is recreated on every reload, the view should stay where the user left it
            if (CameraToRestore is { } restore)
                camera.Set(restore.X, restore.Y, restore.Zoom);
            CameraToRestore = null;

            ZoomButton.IsVisible = true;

            AttachedCamera = camera;
            camera.Changed += CameraChanged;
            ViewerCameraModel?.Attach(camera);
            CameraChanged();
        }

        void EnsureStatusBar()
        {
            if (ZoomButton != null)
                return;
            ZoomButton = new Button
            {
                Margin = new Avalonia.Thickness(6),
                Padding = new Avalonia.Thickness(6, 2),
                FontSize = 11,
                Opacity = 0.8,
                Focusable = false,
                IsVisible = false
            };
            ToolTip.SetTip(ZoomButton, CameraHelpText());
            ZoomButton.PointerEntered += (_, _) => ToolTip.SetTip(ZoomButton, CameraHelpText());
            ZoomButton.Click += (_, _) => Viewer?.Camera?.Reset();

            EditStatusText = new TextBlock { VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center, FontSize = 11 };
            ReadOnlyStatus = new Border
            {
                Child = new TextBlock { Text = "Read only", FontSize = 11, Foreground = Avalonia.Media.Brushes.White },
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center,
                Background = new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.FromArgb(192, 0, 0, 0)),
                Margin = new Avalonia.Thickness(6),
                Padding = new Avalonia.Thickness(4, 2),
                IsHitTestVisible = false,
                IsVisible = false
            };
            var exit = new Button
            {
                Content = "Exit",
                Padding = new Avalonia.Thickness(6, 2),
                FontSize = 11,
                Focusable = false,
                Margin = new Avalonia.Thickness(6, 0, 0, 0)
            };
            ToolTip.SetTip(exit, "Exit the current property editing state");
            exit.Click += (_, _) => PropertyEditorModel?.Close();
            EditStatus = new Border
            {
                Child = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Children = { EditStatusText, exit } },
                Margin = new Avalonia.Thickness(6, 6, 0, 6),
                IsVisible = false
            };

            var bar = new StackPanel
            {
                Orientation = Avalonia.Layout.Orientation.Horizontal,
                HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Right,
                VerticalAlignment = Avalonia.Layout.VerticalAlignment.Bottom,
                ZIndex = 1,
                Children = { EditStatus, ReadOnlyStatus, ZoomButton }
            };
            ViewerPanel.ViewerHost.Children.Add(bar);
        }

        void UpdateEditStatus()
        {
            RunOnUIThread(() =>
            {
                var session = PropertyEditorModel?.Current;
                var readOnly = Viewer != null && DisplayedComponent?.ReadOnly == true;
                UpdateEditOutline(session != null, readOnly);
                if (ReadOnlyStatus != null)
                    ReadOnlyStatus.IsVisible = readOnly;
                if (EditStatus == null)
                    return;
                EditStatus.IsVisible = session != null;
                if (session != null)
                    EditStatusText.Text = $"Editing: {session.Template.EditorTitle} ({session.Component.Name}.{session.Property.Name})";
            });
        }

        // A colored frame over the whole viewer that does not take part in pointer input
        void UpdateEditOutline(bool editing, bool readOnly)
        {
            var setting = SettingModel?.GetContext<ViewerSettingContext>();
            var show = readOnly || (editing && setting != null && setting.ShowEditOutline.Value);
            if (show && EditOutline == null)
            {
                EditOutline = new Border { BorderThickness = new Avalonia.Thickness(3), IsHitTestVisible = false, ZIndex = 1 };
                ViewerPanel.ViewerHost.Children.Add(EditOutline);
            }
            if (EditOutline == null)
                return;
            EditOutline.IsVisible = show;
            if (show)
            {
                if (readOnly)
                    EditOutline.BorderBrush = Avalonia.Media.Brushes.Red;
                else
                {
                    var color = setting.EditOutlineColor.Value;
                    EditOutline.BorderBrush = new Avalonia.Media.SolidColorBrush(Avalonia.Media.Color.FromArgb(color.A, color.R, color.G, color.B));
                }
            }
        }

        string CameraHelpText()
        {
            var text = "Click to reset the view\n\n" +
                "Pan: middle mouse drag, Space + left drag, or WASD (hold Shift for faster); arrow keys when not nudging\n" +
                "Move tool: arrow keys nudge selected nodes (hold Shift for a larger step)\n" +
                "Resize: arrows grow an edge; hold Ctrl to shrink it\n" +
                "Rotate: left / right arrows; Origin: arrow keys (hold Shift for larger steps)\n" +
                "Zoom: mouse wheel at the pointer, or + / -";
            foreach (var id in new[] { "viewer.teleport-to-selection", "viewer.reset-view" })
            {
                var command = EditorCommandRegistry.Commands.FirstOrDefault(command => command.Id == id);
                if (command != null)
                    text += $"\n{command.Name}: {(string.IsNullOrEmpty(command.Shortcut) ? "no shortcut" : command.Shortcut)}";
            }
            return text;
        }

        void DetachCamera()
        {
            if (AttachedCamera != null)
            {
                AttachedCamera.Changed -= CameraChanged;
                ViewerCameraModel?.Detach(AttachedCamera);
            }
            AttachedCamera = null;
        }

        void CameraChanged()
        {
            RunOnUIThread(() =>
            {
                if (ZoomButton != null && AttachedCamera != null)
                    ZoomButton.Content = $"{Math.Round(AttachedCamera.Zoom * 100)}%";
            });
        }

        private ViewerDropHandler DropHandler { get; set; }

        void AttachDrop(Control viewerControl)
        {
            DropHandler = new ViewerDropHandler(ResourceModel);
            ViewerPanel.ViewerHost.SetValue(DragDrop.AllowDropProperty, true);
            ViewerPanel.ViewerHost.AddHandler(DragDrop.DragOverEvent, (_, e) =>
            {
                var canDrop = Viewer?.Component != null && !Viewer.Component.ReadOnly && DropHandler.CanDrop(Project, Viewer.Component);
                e.DragEffects = canDrop ? DragDropEffects.Copy : DragDropEffects.None;
                e.Handled = true;
            });
            ViewerPanel.ViewerHost.AddHandler(DragDrop.DropEvent, (_, e) =>
            {
                e.Handled = true;
                var root = Viewer?.Component;
                if (root == null || root.ReadOnly)
                    return;

                var position = e.GetPosition(Viewer as Control ?? viewerControl);
                var (x, y) = Viewer.Camera?.ScreenToWorld(position.X, position.Y) ?? (position.X, position.Y);
                DropHandler.Drop(Project, root, x, y);
            });
        }

        public void Unload()
        {
            if (HooksAttached)
            {
                HookModel.RemoveHook<OpenComponentHook>(ComponentOpened);
                HookModel.RemoveHook<CloseComponentHook>(ComponentClosed);
                HookModel.RemoveHook<ComponentFocusHook>(ComponentFocus);
                HookModel.RemoveHook<BuildStatusChangedHook>(BuildStatusChanged);
                HookModel.RemoveHook<ViewerContextMenuRequestedHook>(ContextMenuRequested);
                HookModel.RemoveHook<GameStopHook>(GameStop);
                HookModel.RemoveHook<GameStartHook>(GameStart);
                HookModel.RemoveHook<PropertyEditorOpenedHook>(PropertyEditorOpened);
                HookModel.RemoveHook<PropertyEditorClosedHook>(PropertyEditorClosed);
                HookModel.RemoveHook<ViewerEditOutlineChangedHook>(EditOutlineChanged);
                if (SimulationModel != null)
                    SimulationModel.ResetRequested -= SimulationResetRequested;
                HooksAttached = false;
            }
            RemoveViewer();
            Reopening = true;
            IsBuildInProgress = false;
            DisplayedComponent = null;
            UpdateEditStatus();
        }

        void GameStop(GameStopHook hook)
        {
            if (hook.Project != Project)
                return;

            RunOnUIThread(() =>
            {
                IsGameStopped = true;
                RemoveViewer();
            });
        }

        // Removing the viewer shuts down its game instance, a new viewer with a new game is created on start
        void RemoveViewer()
        {
            if (Viewer == null)
                return;

            if ((DisplayedComponent ?? Viewer.Component) is Component component)
                ComponentToReload = component;
            if (Viewer.Camera is ViewerCamera camera)
                CameraToRestore = (camera.X, camera.Y, camera.Zoom);
            DetachCamera();

            Viewer.Unload();
            ViewerPanel.ViewerHost.Children.Remove(Viewer as Control);
            Viewer = null;
            UpdateEditStatus();
        }

        void SimulationResetRequested()
        {
            RunOnUIThread(() =>
            {
                // A stopped game or a running build already reloads the view when it is done
                if (Viewer == null || IsGameStopped || IsBuildInProgress)
                    return;

                RemoveViewer();
                RestartGame();
            });
        }

        void GameStart(GameStartHook hook)
        {
            if (hook.Project != Project)
                return;

            RunOnUIThread(RestartGame);
        }

        void RestartGame()
        {
            var component = ComponentToReload;
            ComponentToReload = null;

            Load();
            if (component != null && !component.Removed && Viewer != null)
            {
                DisplayedComponent = component;
                Viewer.Load(component);
                UpdateEditStatus();
            }
        }

        static void RunOnUIThread(Action action)
        {
            if (Dispatcher.UIThread.CheckAccess())
                action();
            else
                Dispatcher.UIThread.Post(action);
        }

        void ComponentOpened(OpenComponentHook hook)
        {
        }

        void ComponentClosed(CloseComponentHook hook)
        {
            if (hook.Project != Project)
                return;
            if (ComponentToReload != null && ComponentToReload.FullName == hook.Component.FullName)
                ComponentToReload = null;

            if (!ReferenceEquals(DisplayedComponent, hook.Component))
                return;
            if (Viewer != null)
            {
                Viewer.Unload();
            }
            DisplayedComponent = null;
            UpdateEditStatus();
        }

        void ComponentFocus(ComponentFocusHook hook)
        {
            if (hook.Project != Project || !hook.Root)
                return;

            DisplayedComponent = hook.Component;
            UpdateEditStatus();
            if (IsBuildInProgress || IsGameStopped)
            {
                ComponentToReload = hook.Component;
                return;
            }

            if (Viewer != null)
            {
                // Opening another component starts at its origin, reopening the same one keeps the view
                if (CameraComponent != hook.Component?.FullName)
                    Viewer.Camera?.Reset();
                CameraComponent = hook.Component?.FullName;
                Viewer.Load(hook.Component);
            }
        }

        void BuildStatusChanged(BuildStatusChangedHook hook)
        {
            if (hook.Project != Project)
                return;

            if (hook.IsBuilding)
            {
                // Progress updates of a running build are published as building as well
                if (IsBuildInProgress)
                    return;

                Action beginBuild = () =>
                {
                    IsBuildInProgress = true;
                    if (Viewer?.Component is Component component)
                        ComponentToReload = component;
                };

                if (Dispatcher.UIThread.CheckAccess())
                    beginBuild();
                else
                    Dispatcher.UIThread.InvokeAsync(beginBuild).GetAwaiter().GetResult();
                return;
            }

            if (!hook.IsComplete)
                return;

            Dispatcher.UIThread.Post(() =>
            {
                IsBuildInProgress = false;

                // A stopped game keeps the component to reload until it starts, a successful build starts it again
                if (IsGameStopped)
                {
                    if (hook.Succeeded)
                        RestartGame();
                    return;
                }

                var component = ComponentToReload;
                ComponentToReload = null;

                if (!hook.Succeeded || component == null || Viewer == null)
                    return;

                Viewer.Unload();
                Viewer.Load(component);
            });
        }
    }
}
