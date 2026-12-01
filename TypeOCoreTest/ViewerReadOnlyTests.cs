using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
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
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ReadOnlyIndicatorTracksFocusedComponentAndEditing(bool hasCamera)
    {
        if (Application.Current == null)
            AppBuilder.Configure<Application>().UsePlatformDetect().SetupWithoutStarting();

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
        public void Init() { }
        public void Load(Component component) => Component = component;
        public void Unload() => Component = null;
    }

    private sealed class TestTemplate : PanelPropertyTemplate
    {
        public override Control CreateEditor(PropertyEditorSession session) => null;
    }
}
