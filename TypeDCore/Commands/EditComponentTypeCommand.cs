using MsBox.Avalonia;
using MsBox.Avalonia.Enums;
using TypeD.Commands;
using TypeD.ViewModel;
using TypeD.Models.Data;
using TypeD.Models.Data.Hooks;
using TypeD.Models.Interfaces;
using TypeD.Models.Providers.Interfaces;
using TypeD.View.TreeNodes;
using TypeDCore.Commands.Data;
using TypeDCore.View.Dialogs.Project;
using TypeDCore.Models;

namespace TypeDCore.Commands
{
    internal class EditComponentTypeCommand : CustomCommand<ComponentCommandData>, IDisposable
    {
        private readonly IComponentProvider ComponentProvider;
        private readonly ICommandHistoryModel CommandHistoryModel;
        private readonly INodeSelectionModel NodeSelectionModel;
        private readonly IComponentModel ComponentModel;
        private readonly IProjectModel ProjectModel;
        private readonly ISaveModel SaveModel;
        private readonly IHookModel HookModel;
        private readonly ILogModel LogModel;
        private readonly IDisposable Registration;
        private readonly EntityDataTemplateModel Templates;

        public EditComponentTypeCommand(IResourceModel resourceModel, EntityDataTemplateModel templates) : base(resourceModel)
        {
            Templates = templates;
            ComponentProvider = ResourceModel.Get<IComponentProvider>();
            CommandHistoryModel = ResourceModel.Get<ICommandHistoryModel>();
            NodeSelectionModel = ResourceModel.Get<INodeSelectionModel>();
            ComponentModel = ResourceModel.Get<IComponentModel>();
            ProjectModel = ResourceModel.Get<IProjectModel>();
            SaveModel = ResourceModel.Get<ISaveModel>();
            HookModel = ResourceModel.Get<IHookModel>();
            LogModel = ResourceModel.Get<ILogModel>();
            Registration = ResourceModel.Get<IEditorCommandRegistry>().Register(
                "component.edit-type",
                "Edit component",
                "Edit the selected component definition.",
                "global",
                "F2",
                this,
                () => new ComponentCommandData
                {
                    Project = NodeSelectionModel.Project,
                    Component = NodeSelectionModel.SelectedComponentType
                });
        }

        public void Dispose() => Registration.Dispose();

        public override bool CanExecute(ComponentCommandData parameter)
        {
            return parameter?.Project != null
                && parameter.Component != null
                && !parameter.Component.ReadOnly
                && parameter.Component.BaseInheritedComponent != null
                && NodeSelectionModel.IsComponentBrowserActive;
        }

        public override async void Execute(ComponentCommandData parameter)
        {
            try
            {
                if (!CanExecute(parameter))
                    throw new InvalidOperationException("The selected component cannot be edited.");
                if (SaveModel.AnythingToSave)
                {
                    await ShowMessage("Save the project before editing a component.", Icon.Info);
                    return;
                }

                var project = parameter.Project;
                var component = parameter.Component;
                var oldPath = ComponentProvider.GetPath(project, component);
                var oldJson = File.ReadAllText(oldPath);
                var dialog = new CreateComponentTypeDialog(project, component, ComponentProvider.GetBaseTypeComponents());
                if (!await dialog.ShowDialog<bool>(ViewModelBase.MainWindow))
                    return;
                if (SaveModel.AnythingToSave)
                    throw new InvalidOperationException("Save the project before editing a component.");

                var fields = dialog.ViewModel;
                var newFullName = $"{fields.FullNamespace}.{fields.ComponentName}";
                var newPath = ComponentProvider.GetPath(project, newFullName);
                var newJson = ComponentDefinitionEdit.Update(oldJson, fields.ComponentName, fields.FullNamespace,
                    fields.ParentComponent, fields.IconName, fields.ComponentUpdatable, fields.ComponentDrawable,
                    fields.CustomProperties);
                if (oldPath == newPath && oldJson == newJson)
                    return;

                void Change(string from, string to, string expected, string replacement)
                {
                    if (SaveModel.AnythingToSave)
                        throw new InvalidOperationException("Save the project before undoing or redoing a component edit.");
                    var opened = NodeSelectionModel.OpenedComponent;
                    if (opened != null && NodeSelectionModel.Project == project
                        && (opened.FullName == component.FullName || opened.FullName == newFullName))
                        ComponentModel.Close(project, opened);
                    var fromType = from == oldPath ? component.FullName : newFullName;
                    var toType = to == newPath ? newFullName : component.FullName;
                    Templates.ValidateTypeRename(fromType, toType);
                    ComponentDefinitionEdit.Write(from, to, expected, replacement);
                    Templates.RenameType(fromType, toType);
                    RefreshTree(project, from, to);
                }

                Change(oldPath, newPath, oldJson, newJson);
                CommandHistoryModel.Record("Edit component", $"Edited {component.FullName}.",
                    () => Change(newPath, oldPath, newJson, oldJson),
                    () => Change(oldPath, newPath, oldJson, newJson));
                await SaveModel.Save(project);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException
                or System.Text.Json.JsonException or InvalidOperationException or ArgumentException)
            {
                LogModel.Log($"Could not edit component: {exception}");
                await ShowMessage($"Could not edit the component: {exception.Message}", Icon.Error);
            }
        }

        private void RefreshTree(Project project, string oldPath, string newPath)
        {
            var previous = project.ComponentTree;
            project.ComponentTree = new Tree();
            try
            {
                ProjectModel.BuildComponentTree(project);
            }
            catch (Exception exception) when (exception is IOException or InvalidOperationException
                or System.Text.Json.JsonException or ArgumentException or NullReferenceException)
            {
                project.ComponentTree = previous;
                RemoveEditedNodes(previous.Nodes, project, oldPath, newPath);
                LogModel.Log($"Component tree could not be refreshed after editing: {exception}");
                _ = ShowMessage("The definition was saved, but the component browser could not be refreshed. Fix incompatible component definitions manually and reopen the project.", Icon.Warning);
                HookModel.Shoot(new ComponentTreeBuiltHook(previous));
            }
        }

        private void RemoveEditedNodes(IList<Node> nodes, Project project, string oldPath, string newPath)
        {
            var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            for (var index = nodes.Count - 1; index >= 0; index--)
            {
                var node = nodes[index];
                if (node.Item is Component component)
                {
                    var path = ComponentProvider.GetPath(project, component);
                    if (string.Equals(path, oldPath, comparison) || string.Equals(path, newPath, comparison))
                    {
                        nodes.RemoveAt(index);
                        continue;
                    }
                }
                RemoveEditedNodes(node.Nodes, project, oldPath, newPath);
            }
        }

        private static Task ShowMessage(string message, Icon icon)
        {
            return MessageBoxManager.GetMessageBoxStandard("Edit component", message, ButtonEnum.Ok, icon)
                .ShowWindowDialogAsync(ViewModelBase.MainWindow);
        }
    }
}
