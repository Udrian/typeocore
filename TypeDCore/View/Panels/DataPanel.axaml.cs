using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using MsBox.Avalonia;
using MsBox.Avalonia.Enums;
using System.Text.Json;
using TypeD.Models.Data;
using TypeD.Models.Data.Hooks;
using TypeD.Models.Interfaces;
using TypeD.ViewModel;
using TypeDCore.Models;
using TypeDCore.Models.Data;
using TypeDCore.ViewModel.Panels;

namespace TypeDCore.View.Panels;

/// <summary>Edits entity data children in a project-wide table.</summary>
public partial class DataPanel : UserControl, IDisposable
{
    private readonly DataPanelViewModel _viewModel;
    private readonly Project _project;
    private readonly IPropertyModel _properties;
    private readonly IEditorCommandRegistry _commands;
    private readonly INodeSelectionModel _selection;
    private readonly ILogModel _log;
    private readonly EntityDataTemplateModel _dataTemplates;
    private readonly bool _ownsDataTemplates;
    private readonly List<PropertyNode> _nodes = new();
    private readonly Dictionary<(Type, Type), IDataTemplate> _templates = new();
    private readonly Dictionary<(string Type, string Name), double> _columnWidths = new();
    private readonly List<List<Control>> _columnCells = new();
    private const double MinimumColumnWidth = 40;
    private bool _changingCell;
    private bool _filterRefreshPending;

    /// <summary>Creates a data panel for a project.</summary>
    public DataPanel(Project project, IResourceModel resources)
        : this(project, resources, new EntityDataTemplateModel(project, resources))
    {
        _ownsDataTemplates = true;
    }

    internal DataPanel(Project project, IResourceModel resources, EntityDataTemplateModel dataTemplates)
    {
        InitializeComponent();
        _project = project;
        _properties = resources.Get<IPropertyModel>();
        _commands = resources.Get<IEditorCommandRegistry>();
        _selection = resources.Get<INodeSelectionModel>();
        _log = resources.Get<ILogModel>();
        _dataTemplates = dataTemplates;
        var opened = ReferenceEquals(_selection.Project, project) ? _selection.OpenedComponent : null;
        _viewModel = new DataPanelViewModel(project, resources.Get<IHookModel>(), opened);
        DataContext = _viewModel;
        _viewModel.RowsChanged += BuildTable;
        _viewModel.PropertyChangedInProject += RefreshProperty;
        _dataTemplates.Changed += BuildTable;
        BuildTable();
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        _viewModel.RowsChanged -= BuildTable;
        _viewModel.PropertyChangedInProject -= RefreshProperty;
        _dataTemplates.Changed -= BuildTable;
        _viewModel.Dispose();
        if (_ownsDataTemplates) _dataTemplates.Dispose();
    }

    private void ClearNamespace_Click(object sender, RoutedEventArgs e) => _viewModel.SelectedNamespace = null;

    private void Mode_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_viewModel != null) BuildTable();
    }

    private void AddTemplate_Click(object sender, RoutedEventArgs e)
    {
        if (_viewModel.SelectedDefinition != null)
            TryTemplateChange(() => _dataTemplates.Create(_viewModel.SelectedDefinition));
    }

    private void Panel_GotFocus(object sender, RoutedEventArgs e)
    {
        _selection.SetComponentBrowserActive(_project, null);
        _selection.SetNoTreeActive();
    }

    private void BuildTable()
    {
        _filterRefreshPending = false;
        _nodes.Clear();
        Table.Children.Clear();
        Table.RowDefinitions.Clear();
        Table.ColumnDefinitions.Clear();
        _columnCells.Clear();
        var templateMode = ModePicker.SelectedIndex == 1;
        NamespacePicker.IsEnabled = !templateMode;
        ClearNamespaceButton.IsEnabled = !templateMode;
        AddTemplateButton.IsVisible = templateMode;
        AddTemplateButton.IsEnabled = _viewModel.SelectedDefinition != null;
        AddColumn(("", ""), 280);
        foreach (var column in _viewModel.Columns)
            AddColumn((_viewModel.SelectedType, column.Name), 180);
        if (!templateMode)
            AddColumn(("", "template"), 180);
        Table.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        AddCell(new TextBlock { Text = templateMode ? "Template name" : "Entity / data", FontWeight = FontWeight.SemiBold }, 0, 0);
        for (var column = 0; column < _viewModel.Columns.Count; column++)
            AddCell(new TextBlock { Text = _viewModel.Columns[column].Name, FontWeight = FontWeight.SemiBold }, 0, column + 1);
        if (!templateMode)
            AddCell(new TextBlock { Text = "Template", FontWeight = FontWeight.SemiBold }, 0, _viewModel.Columns.Count + 1);
        if (templateMode)
        {
            BuildTemplateRows();
            AddDividers(false);
            return;
        }
        if (_viewModel.Rows.Count == 0)
        {
            Table.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            AddCell(new TextBlock
            {
                Text = _viewModel.SelectedType == null ? "Select an EntityData type." : "No matching entity data instances.",
                Opacity = 0.7
            }, 1, 0);
        }

        for (var rowIndex = 0; rowIndex < _viewModel.Rows.Count; rowIndex++)
        {
            var row = _viewModel.Rows[rowIndex];
            Table.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            AddCell(new TextBlock { Text = row.Path, TextTrimming = TextTrimming.CharacterEllipsis }, rowIndex + 1, 0, row.Path);
            for (var column = 0; column < _viewModel.Columns.Count; column++)
            {
                var name = _viewModel.Columns[column].Name;
                var property = row.Data.Properties.FirstOrDefault(item => item.Name == name && !item.Hidden);
                if (property == null) continue;
                Action<PropertyNode, object> changed = (node, value) =>
                {
                    _changingCell = true;
                    try
                    {
                        if (!_commands.Execute("component.change-property", new ChangePropertyCommandData
                        {
                            Project = _project,
                            Component = node.Component,
                            Property = node.Property,
                            Value = value
                        }))
                            throw new InvalidOperationException($"Could not change property '{node.Property.Name}'.");
                    }
                    finally
                    {
                        _changingCell = false;
                    }
                };
                AddPropertyEditor(row.Data, property, changed, rowIndex + 1, column + 1);
            }
            AddTemplatePicker(row.Data, rowIndex + 1, _viewModel.Columns.Count + 1);
        }

        AddDividers(true);
    }

    private void AddDividers(bool includeTemplate)
    {
        AddColumnDivider(0, ("", ""));
        for (var column = 0; column < _viewModel.Columns.Count; column++)
            AddColumnDivider(column + 1, (_viewModel.SelectedType, _viewModel.Columns[column].Name));
        if (includeTemplate) AddColumnDivider(_viewModel.Columns.Count + 1, ("", "template"));
    }

    private void BuildTemplateRows()
    {
        var selected = _viewModel.SelectedDefinition;
        var query = _viewModel.SearchText.Trim();
        var templates = _dataTemplates.ForType(_viewModel.SelectedType)
            .Where(template => string.IsNullOrEmpty(query)
                || template.Name.Contains(query, StringComparison.OrdinalIgnoreCase)
                || template.Values.Values.Any(value => value.ToString().Contains(query, StringComparison.OrdinalIgnoreCase)))
            .ToList();
        if (templates.Count == 0)
        {
            Table.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            AddCell(new TextBlock
            {
                Text = selected == null ? "Select an EntityData type." : "No matching templates. Use Add template to create one.",
                Opacity = 0.7
            }, 1, 0);
            return;
        }
        for (var index = 0; index < templates.Count; index++)
        {
            var template = templates[index];
            var editor = _dataTemplates.CreateEditor(template, selected);
            var name = new TextBox { Text = template.Name };
            name.LostFocus += (_, _) =>
            {
                if (!_dataTemplates.Rename(template, name.Text))
                {
                    name.Text = template.Name;
                    _ = ShowTemplateError("Template names must be nonempty and unique for the selected data type.");
                }
            };
            Table.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            AddCell(name, index + 1, 0);
            for (var column = 0; column < _viewModel.Columns.Count; column++)
            {
                var property = editor.Properties.FirstOrDefault(item => item.Name == _viewModel.Columns[column].Name);
                if (property == null) continue;
                AddPropertyEditor(editor, property, (node, value) =>
                {
                    _changingCell = true;
                    try
                    {
                        TryTemplateChange(() => _dataTemplates.Update(template, node.Property, value));
                        node.RefreshValue();
                    }
                    finally { _changingCell = false; }
                }, index + 1, column + 1);
            }
        }
    }

    private sealed record TemplateOption(string Label, EntityDataTemplate Template)
    {
        public override string ToString() => Label;
    }

    private void AddTemplatePicker(Component data, int row, int column)
    {
        var options = new List<TemplateOption> { new("No template", null) };
        options.AddRange(_dataTemplates.ForType(data.FullName).Select(template => new TemplateOption(template.Name, template)));
        var linked = _dataTemplates.Linked(data);
        var linkId = EntityDataTemplateModel.LinkId(data);
        if (linked == null && !string.IsNullOrEmpty(linkId))
            options.Add(new TemplateOption("Missing template", null));
        var picker = new ComboBox
        {
            Tag = "TemplatePicker",
            ItemsSource = options,
            SelectedItem = linked == null && !string.IsNullOrEmpty(linkId)
                ? options.Last() : options.First(option => ReferenceEquals(option.Template, linked)),
            IsEnabled = !data.ReadOnly && !data.Removed
        };
        picker.SelectionChanged += (_, _) =>
        {
            if (picker.SelectedItem is TemplateOption option)
                if (!TryTemplateChange(() => _dataTemplates.SetTemplate(data, option.Template)))
                    Dispatcher.UIThread.Post(BuildTable);
        };
        AddCell(picker, row, column);
    }

    private void AddPropertyEditor(Component component, Property property, Action<PropertyNode, object> changed, int row, int column)
    {
        var definition = _properties.Get(property.Type);
        var templateType = property.PropertyTemplateType ?? definition?.PropertyTemplateType ?? property.Type;
        var editorTemplate = _properties.GetTemplate(templateType);
        var node = editorTemplate?.CreateNode(component, property, changed)
            ?? definition?.CreateNode(component, property, changed)
            ?? new PropertyNode(component, property, changed);
        var key = (property.Type, templateType);
        if (!_templates.TryGetValue(key, out var template))
        {
            template = editorTemplate?.CreateTemplate()
                ?? _properties.Get(templateType)?.CreateTemplate()
                ?? definition?.CreateTemplate();
            if (template != null) _templates.Add(key, template);
        }
        Control content;
        if (template == null)
            content = new TextBlock { Text = property.Value?.ToString() ?? "", Opacity = 0.6 };
        else
        {
            _nodes.Add(node);
            content = new ContentControl { Content = node, ContentTemplate = template };
            content.LostFocus += (_, _) => Dispatcher.UIThread.Post(() =>
            {
                if (_filterRefreshPending && !content.IsKeyboardFocusWithin)
                    _viewModel.RefreshRows();
            });
        }
        AddCell(content, row, column,
            template == null ? $"No editor is registered for {property.Type.FullName}." : property.Description);
    }

    private static Task ShowTemplateError(string message) =>
        MessageBoxManager.GetMessageBoxStandard("Data template", message, ButtonEnum.Ok, Icon.Error)
            .ShowWindowDialogAsync(ViewModelBase.MainWindow);

    private bool TryTemplateChange(Action action)
    {
        try { action(); return true; }
        catch (Exception exception) when (exception is InvalidOperationException or JsonException or IOException
            or UnauthorizedAccessException or NotSupportedException or ArgumentException)
        {
            _log.Log($"Could not update EntityData template: {exception}");
            _ = ShowTemplateError(exception.Message);
            return false;
        }
    }

    private void AddColumn((string Type, string Name) key, double defaultWidth)
    {
        var width = _columnWidths.TryGetValue(key, out var saved) ? saved : defaultWidth;
        Table.ColumnDefinitions.Add(new ColumnDefinition(new GridLength(width)) { MinWidth = MinimumColumnWidth });
        _columnCells.Add(new List<Control>());
    }

    private void AddColumnDivider(int column, (string Type, string Name) key)
    {
        var definition = Table.ColumnDefinitions[column];
        var divider = new Border
        {
            Width = 8,
            Background = Brushes.Transparent,
            HorizontalAlignment = HorizontalAlignment.Right,
            Cursor = new Cursor(StandardCursorType.SizeWestEast),
            ZIndex = 1,
            Tag = column
        };
        IPointer dragging = null;
        double startX = 0;
        double startWidth = 0;
        void SetWidth(double width)
        {
            width = Math.Max(MinimumColumnWidth, width);
            definition.Width = new GridLength(width);
            _columnWidths[key] = width;
        }
        divider.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(divider).Properties.IsLeftButtonPressed) return;
            if (e.ClickCount == 2)
            {
                SetWidth(FitColumn(column));
                e.Handled = true;
                return;
            }
            dragging = e.Pointer;
            startX = e.GetPosition(Table).X;
            startWidth = definition.Width.Value;
            e.Pointer.Capture(divider);
            e.Handled = true;
        };
        divider.PointerMoved += (_, e) =>
        {
            if (!ReferenceEquals(dragging, e.Pointer)) return;
            SetWidth(startWidth + e.GetPosition(Table).X - startX);
            e.Handled = true;
        };
        divider.PointerReleased += (_, e) =>
        {
            if (!ReferenceEquals(dragging, e.Pointer)) return;
            dragging = null;
            e.Pointer.Capture(null);
            e.Handled = true;
        };
        divider.PointerCaptureLost += (_, _) => dragging = null;
        Grid.SetColumn(divider, column);
        Grid.SetRowSpan(divider, Table.RowDefinitions.Count);
        Table.Children.Add(divider);
    }

    private double FitColumn(int column)
    {
        var width = MinimumColumnWidth;
        foreach (var cell in _columnCells[column])
        {
            cell.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            var desiredWidth = cell.DesiredSize.Width;
            foreach (var input in cell.GetVisualDescendants().OfType<TextBox>().Where(input => input.IsEffectivelyVisible))
            {
                var text = new TextBlock
                {
                    Text = input.Text,
                    FontFamily = input.FontFamily,
                    FontSize = input.FontSize,
                    FontWeight = input.FontWeight,
                    FontStyle = input.FontStyle,
                    FontStretch = input.FontStretch
                };
                text.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                var inputWidth = text.DesiredSize.Width + input.Padding.Left + input.Padding.Right
                    + input.BorderThickness.Left + input.BorderThickness.Right;
                desiredWidth += Math.Max(0, inputWidth - input.DesiredSize.Width);
            }
            width = Math.Max(width, desiredWidth);
        }
        return Math.Ceiling(width);
    }

    private void AddCell(Control content, int row, int column, string tooltip = null)
    {
        var cell = new Border
        {
            Child = content,
            Padding = new Thickness(6, 3),
            BorderThickness = new Thickness(0, 0, 1, 1),
            BorderBrush = Brushes.Gray
        };
        if (!string.IsNullOrEmpty(tooltip)) ToolTip.SetTip(cell, tooltip);
        Grid.SetRow(cell, row);
        Grid.SetColumn(cell, column);
        _columnCells[column].Add(cell);
        Table.Children.Add(cell);
    }

    private void RefreshProperty(PropertyChangedHook hook)
    {
        foreach (var node in _nodes.Where(node => ReferenceEquals(node.Property, hook.Property)))
            node.RefreshValue();
        if (string.IsNullOrWhiteSpace(_viewModel.SearchText)) return;
        if (_changingCell)
            _filterRefreshPending = true;
        else
            _viewModel.RefreshRows();
    }
}
