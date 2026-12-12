using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using MsBox.Avalonia;
using MsBox.Avalonia.Enums;
using TypeD.Commands;
using TypeD.Models.Data;
using TypeD.Models.Interfaces;
using TypeD.ViewModel;
using TypeDCore.Commands.Data;
using TypeDCore.Models;
using TypeDCore.Models.Data;
using TypeOEngine.Typedeaf.Core.Entities;

namespace TypeDCore.Commands;

internal sealed class SetEntityDataTemplateCommand : CustomCommand<ComponentCommandData>, IDisposable
{
    private readonly EntityDataTemplateModel _templates;
    private readonly INodeSelectionModel _selection;
    private readonly IDisposable _registration;

    internal SetEntityDataTemplateCommand(IResourceModel resources, EntityDataTemplateModel templates) : base(resources)
    {
        _templates = templates;
        _selection = resources.Get<INodeSelectionModel>();
        _registration = resources.Get<IEditorCommandRegistry>().Register(
            "entity-data.set-template", "Set EntityData template",
            "Select a data template for the selected EntityData instance.", "global", string.Empty, this,
            () => new ComponentCommandData { Project = _selection.Project, Component = _selection.SelectedNode });
    }

    public void Dispose() => _registration.Dispose();

    public override bool CanExecute(ComponentCommandData parameter) =>
        parameter?.Project != null && parameter.Component is { ReadOnly: false, Removed: false } data
        && data.IsBasedOn(typeof(EntityData)) && data.ParentComponent?.IsBasedOn(typeof(Entity)) == true;

    public override async void Execute(ComponentCommandData parameter)
    {
        if (!CanExecute(parameter))
            return;
        var choices = _templates.ForType(parameter.Component.FullName);
        var list = new ListBox
        {
            ItemsSource = choices,
            SelectedItem = _templates.Linked(parameter.Component),
            MinHeight = 120
        };
        var apply = new Button { Content = "_Apply", HorizontalAlignment = HorizontalAlignment.Right };
        var cancel = new Button { Content = "_Cancel" };
        var buttons = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Spacing = 8,
            Children = { apply, cancel }
        };
        var window = new Window
        {
            Title = "Set EntityData template",
            Width = 400,
            Height = 300,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new DockPanel
            {
                Margin = new Thickness(16),
                LastChildFill = true,
                Children =
                {
                    new TextBlock { Text = choices.Count == 0 ? "No templates exist for this data type." : "Select a template:", Margin = new Thickness(0, 0, 0, 8) },
                    buttons,
                    list
                }
            }
        };
        DockPanel.SetDock(((DockPanel)window.Content).Children[0], Avalonia.Controls.Dock.Top);
        DockPanel.SetDock(buttons, Avalonia.Controls.Dock.Bottom);
        apply.IsEnabled = list.SelectedItem != null;
        list.SelectionChanged += (_, _) => apply.IsEnabled = list.SelectedItem != null;
        apply.Click += (_, _) => window.Close(list.SelectedItem as EntityDataTemplate);
        cancel.Click += (_, _) => window.Close(null);
        var selected = await window.ShowDialog<EntityDataTemplate>(ViewModelBase.MainWindow);
        if (selected == null)
            return;
        await Set(parameter.Component, selected);
    }

    internal async void Unlink(Component component) => await Set(component, null);

    private async Task Set(Component component, EntityDataTemplate template)
    {
        try { _templates.SetTemplate(component, template); }
        catch (Exception exception) when (exception is InvalidOperationException or System.Text.Json.JsonException
            or IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            ResourceModel.Get<ILogModel>().Log($"Could not set EntityData template: {exception}");
            await MessageBoxManager.GetMessageBoxStandard("Data template", exception.Message, ButtonEnum.Ok, Icon.Error)
                .ShowWindowDialogAsync(ViewModelBase.MainWindow);
        }
    }
}
