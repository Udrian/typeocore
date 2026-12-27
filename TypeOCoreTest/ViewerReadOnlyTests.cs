using System.Reflection;
using System.Runtime.Loader;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;
using TypeD.Models.Data;
using TypeD.Models.Data.Hooks;
using TypeD.Models.Data.SettingContexts;
using TypeD.Models.Interfaces;
using TypeD.View.Viewer;
using TypeD.ViewModel;
using TypeDCore.Models.Data.Hooks;
using TypeDCore.Models.Data.SettingContexts;
using TypeDCore.View.Panels;

namespace TypeOCoreTest;

[Collection("EditorStaticResources")]
public class ViewerReadOnlyTests
{
    [Fact]
    public Task ReopeningPanelReplacesViewerAndTracksCurrentComponent() =>
        AvaloniaTestSession.Run(VerifyReopeningPanel);

    private static void VerifyReopeningPanel()
    {
        var project = ComponentCreationTests.MakeProject();
        var hooks = (IHookModel)Activator.CreateInstance(typeof(Component).Assembly.GetType("TypeD.Models.HookModel", true));
        var viewers = new List<TestViewer>();
        Component selected = null;
        var selection = Proxy<INodeSelectionModel>((method, _) => method.Name switch
        {
            "get_Project" => project,
            "get_OpenedComponent" => selected,
            _ => null
        });
        var panels = Proxy<IPanelModel>((method, _) =>
        {
            if (method.Name != nameof(IPanelModel.CreateViewer)) return null;
            var viewer = new TestViewer(true);
            viewers.Add(viewer);
            return viewer;
        });
        var settings = Proxy<ISettingModel>((method, _) =>
            method.GetGenericArguments()[0] == typeof(ViewerSettingContext) ? new ViewerSettingContext() : new MainWindowSettingContext());
        var commands = Proxy<IEditorCommandRegistry>((_, _) => Array.Empty<EditorCommand>());
        var notify = Proxy<IUINotifyModel>((_, _) => null);
        var resources = Proxy<IResourceModel>((method, _) =>
        {
            var service = method.GetGenericArguments()[0];
            if (service == typeof(IHookModel)) return hooks;
            if (service == typeof(IPanelModel)) return panels;
            if (service == typeof(ISettingModel)) return settings;
            if (service == typeof(IEditorCommandRegistry)) return commands;
            if (service == typeof(INodeSelectionModel)) return selection;
            if (service == typeof(IUINotifyModel)) return notify;
            return null;
        });
        var resourceProperty = typeof(ViewModelBase).GetProperty(nameof(ViewModelBase.ResourceModel));
        var previousResources = resourceProperty.GetValue(null);
        resourceProperty.SetValue(null, resources);
        var oldContext = new AssemblyLoadContext("old-viewer-" + Guid.NewGuid(), isCollectible: true);
        try
        {
            var panel = new ViewerPanel(project);
            var viewModel = panel.DataContext;
            var load = viewModel.GetType().GetMethod("Load");
            var unload = viewModel.GetType().GetMethod("Unload");
            var host = panel.FindControl<Grid>("ViewerHost");
            selected = new Component { ClassName = "First" };
            hooks.Shoot(new ComponentFocusHook { Project = project, Component = selected, Root = true });
            load.Invoke(viewModel, null);
            Assert.Same(selected, viewers[0].Component);
            var oldAssembly = oldContext.LoadFromAssemblyPath(typeof(ViewerUnloadedHook).Assembly.Location);
            var oldHookType = oldAssembly.GetType(typeof(ViewerUnloadedHook).FullName, true);
            var oldHook = oldHookType.GetConstructor(Type.EmptyTypes).Invoke(null);
            oldHookType.GetProperty(nameof(ViewerUnloadedHook.Project)).SetValue(oldHook, project);
            var delivered = 0;
            hooks.AddHook<ViewerUnloadedHook>(hook => { if (hook.Project == project) delivered++; });
            viewers[0].RenderFrame = () => hooks.Shoot("TypeDCore.Models.Data.Hooks.ViewerUnloaded", oldHook);
            Assert.Throws<NullReferenceException>(() => viewers[0].RenderFrame());
            viewers[0].Camera.Set(13, 25, 2);
            hooks.Shoot(new BuildStatusChangedHook { Project = project, IsBuilding = true });

            unload.Invoke(viewModel, null);
            Assert.DoesNotContain(viewers[0], host.Children);
            hooks.Shoot(new BuildStatusChangedHook { Project = project, IsComplete = true, Succeeded = true });
            selected = new Component { ClassName = "Second", ReadOnly = true };
            load.Invoke(viewModel, null);
            Assert.Equal(2, viewers.Count);
            Assert.Same(selected, viewers[1].Component);
            Assert.Equal(0, viewers[1].Camera.X);
            Assert.Equal(0, viewers[1].Camera.Y);
            Assert.Equal(1, viewers[1].Camera.Zoom);
            Assert.Single(host.Children.OfType<TestViewer>());
            viewers[1].RenderFrame = () => hooks.Shoot(new ViewerUnloadedHook { Project = project });
            foreach (var activeViewer in host.Children.OfType<TestViewer>())
                activeViewer.RenderFrame();
            Assert.Equal(1, delivered);
            var status = (Border)viewModel.GetType().GetProperty("ReadOnlyStatus", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(viewModel);
            Assert.True(status.IsVisible);

            Dispatcher.UIThread.RunJobs();
            var loads = viewers[1].LoadCount;
            var unloads = viewers[1].UnloadCount;
            hooks.Shoot(new BuildStatusChangedHook { Project = project, IsBuilding = true });
            hooks.Shoot(new BuildStatusChangedHook { Project = project, IsComplete = true, Succeeded = false });
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(loads, viewers[1].LoadCount);
            Assert.Equal(unloads, viewers[1].UnloadCount);
            hooks.Shoot(new BuildStatusChangedHook { Project = project, IsBuilding = true });
            hooks.Shoot(new BuildStatusChangedHook { Project = project, IsComplete = true, Succeeded = true });
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(loads + 1, viewers[1].LoadCount);
            Assert.Equal(unloads + 1, viewers[1].UnloadCount);
            Assert.Same(selected, viewers[1].Component);

            selected = new Component { ClassName = "Third" };
            hooks.Shoot(new ComponentFocusHook { Project = project, Component = selected, Root = true });
            Assert.Same(selected, viewers[1].Component);
            Assert.False(status.IsVisible);
            unload.Invoke(viewModel, null);
            Assert.Empty(host.Children.OfType<TestViewer>());
            selected = null;
            load.Invoke(viewModel, null);
            Assert.Null(viewers[2].Component);
            Assert.False(status.IsVisible);
            unload.Invoke(viewModel, null);
        }
        finally
        {
            oldContext.Unload();
            resourceProperty.SetValue(null, previousResources);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task ReadOnlyIndicatorTracksFocusedComponentAndEditing(bool hasCamera) =>
        AvaloniaTestSession.Run(() => VerifyReadOnlyIndicator(hasCamera));

    private static void VerifyReadOnlyIndicator(bool hasCamera)
    {
        var project = ComponentCreationTests.MakeProject();
        var hooks = (IHookModel)Activator.CreateInstance(typeof(Component).Assembly.GetType("TypeD.Models.HookModel", true));
        var viewerSettings = new ViewerSettingContext();
        var mainSettings = new MainWindowSettingContext();
        var viewer = new TestViewer(hasCamera);
        PropertyEditorSession session = null;
        var notify = Proxy<IUINotifyModel>((_, _) => null);
        var panels = Proxy<IPanelModel>((method, _) => method.Name == nameof(IPanelModel.CreateViewer) ? viewer : null);
        var settings = Proxy<ISettingModel>((method, _) =>
            method.GetGenericArguments()[0] == typeof(ViewerSettingContext) ? viewerSettings : mainSettings);
        var commands = Proxy<IEditorCommandRegistry>((_, _) => Array.Empty<EditorCommand>());
        var editor = Proxy<IPropertyEditorModel>((method, _) => method.Name == "get_Current" ? session : null);
        var resources = Proxy<IResourceModel>((method, _) =>
        {
            var service = method.GetGenericArguments()[0];
            if (service == typeof(IHookModel)) return hooks;
            if (service == typeof(IPanelModel)) return panels;
            if (service == typeof(ISettingModel)) return settings;
            if (service == typeof(IEditorCommandRegistry)) return commands;
            if (service == typeof(IPropertyEditorModel)) return editor;
            if (service == typeof(IUINotifyModel)) return notify;
            return null;
        });
        var resourceProperty = typeof(ViewModelBase).GetProperty(nameof(ViewModelBase.ResourceModel));
        var previousResources = resourceProperty.GetValue(null);
        resourceProperty.SetValue(null, resources);
        try
        {
            var panel = new ViewerPanel(project);
            var viewModel = panel.DataContext;
            viewModel.GetType().GetMethod("Load").Invoke(viewModel, null);
            T Get<T>(string name) => (T)viewModel.GetType().GetProperty(name, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(viewModel);
            var status = Get<Border>("ReadOnlyStatus");
            var zoom = Get<Button>("ZoomButton");
            Assert.False(status.IsVisible);
            Assert.Equal(hasCamera, zoom.IsVisible);

            var readOnly = new Component { ClassName = "ReadOnly", ReadOnly = true };
            viewerSettings.ShowEditOutline.Value = false;
            hooks.Shoot(new ComponentFocusHook { Project = project, Component = readOnly, Root = true });
            var outline = Get<Border>("EditOutline");
            Assert.True(status.IsVisible);
            Assert.Equal("Read only", Assert.IsType<TextBlock>(status.Child).Text);
            Assert.True(outline.IsVisible);
            Assert.Equal(Colors.Red, ((ISolidColorBrush)outline.BorderBrush).Color);
            Assert.False(outline.IsHitTestVisible);
            var host = panel.FindControl<Grid>("ViewerHost");
            host.Measure(new Size(400, 300));
            host.Arrange(new Rect(0, 0, 400, 300));
            var statusBar = Assert.IsType<StackPanel>(status.Parent);
            var statusPosition = statusBar.Bounds.Position + status.Bounds.Position;
            Assert.True(status.Bounds.Width > 0);
            Assert.True(statusPosition.X > 200 && statusPosition.Y > 250);
            Assert.True(statusPosition.X + status.Bounds.Width <= 400);
            Assert.True(statusPosition.Y + status.Bounds.Height <= 300);
            if (hasCamera)
                Assert.True(status.Bounds.Right <= zoom.Bounds.Left);

            var editable = new Component { ClassName = "Editable" };
            session = new PropertyEditorSession(editable, new Property { Name = "Points" }, null, new TestTemplate());
            hooks.Shoot(new PropertyEditorOpenedHook { Session = session });
            Assert.True(status.IsVisible);
            Assert.Equal(Colors.Red, ((ISolidColorBrush)outline.BorderBrush).Color);
            Assert.True(Get<Border>("EditStatus").IsVisible);

            viewerSettings.ShowEditOutline.Value = true;
            hooks.Shoot(new ComponentFocusHook { Project = project, Component = editable, Root = true });
            Assert.False(status.IsVisible);
            Assert.True(outline.IsVisible);
            var editColor = viewerSettings.EditOutlineColor.Value;
            Assert.Equal(Color.FromArgb(editColor.A, editColor.R, editColor.G, editColor.B), ((ISolidColorBrush)outline.BorderBrush).Color);
            session = null;
            hooks.Shoot(new PropertyEditorClosedHook());
            Assert.False(outline.IsVisible);

            hooks.Shoot(new ComponentFocusHook { Project = project, Component = readOnly, Root = true });
            hooks.Shoot(new CloseComponentHook { Project = project, Component = editable });
            Assert.True(status.IsVisible);
            hooks.Shoot(new GameStopHook { Project = project });
            Assert.False(status.IsVisible);
            hooks.Shoot(new GameStartHook { Project = project });
            Assert.True(status.IsVisible);
            hooks.Shoot(new CloseComponentHook { Project = project, Component = readOnly });
            Assert.False(status.IsVisible);
            Assert.False(outline.IsVisible);
            viewModel.GetType().GetMethod("Unload").Invoke(viewModel, null);
        }
        finally
        {
            resourceProperty.SetValue(null, previousResources);
        }
    }

    private static T Proxy<T>(Func<MethodInfo, object[], object> callback) where T : class
    {
        var proxy = DispatchProxy.Create<T, ComponentCreationTests.CallbackProxy>();
        ((ComponentCreationTests.CallbackProxy)(object)proxy).Callback = callback;
        return proxy;
    }

    private sealed class TestViewer : Control, IViewer
    {
        public TestViewer(bool hasCamera) => Camera = hasCamera ? new ViewerCamera() : null;
        public Project Project { get; set; }
        public Component Component { get; private set; }
        public ViewerCamera Camera { get; }
        public Action RenderFrame { get; set; }
        public int LoadCount { get; private set; }
        public int UnloadCount { get; private set; }
        public void Init() { }
        public void Load(Component component) { LoadCount++; Component = component; }
        public void Unload() { UnloadCount++; Component = null; }
    }

    private sealed class TestTemplate : PanelPropertyTemplate
    {
        public override Control CreateEditor(PropertyEditorSession session) => null;
    }
}
