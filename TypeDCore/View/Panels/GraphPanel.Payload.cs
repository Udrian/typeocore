using System.Reflection;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using TypeD.Helpers;
using TypeD.Models.Data;
using TypeD.Models.Interfaces;
using TypeD.ViewModel;
using TypeDCore.Code;
using TypeDCore.Models.Data.Hooks;
using TypeOEngine.Typedeaf.Core.Attributes;

namespace TypeDCore.View.Panels;

public partial class GraphPanel
{
    private int PayloadConnectionCount(string key, IReadOnlyList<EventGraphInput> inputs)
    {
        var configurable = inputs.Where(input => EventGraphPayload.CanConfigure(input.EventType))
            .Select(input => input.Name).ToHashSet(StringComparer.Ordinal);
        return AllConnections().Count(edge => edge.Target == key && edge.Input != null && configurable.Contains(edge.Input));
    }

    private Control CreatePayloadConnector(EventConnection connection, EventGraphInput input)
    {
        var inherited = _inheritedConnections.Contains(connection);
        var button = new Button
        {
            Tag = connection, Name = "InputPayloadConnector",
            Width = 18, Height = 18, MinWidth = 0, MinHeight = 0, Padding = new Thickness(0),
            Margin = new Thickness(-10, 0, 0, 0), Background = Brushes.Transparent,
            Content = new PathIcon
            {
                Data = Geometry.Parse("M6,0 L12,6 L6,12 L0,6 Z"), Width = 12, Height = 12,
                Foreground = connection.PayloadValues?.Count > 0 ? Brushes.Gold : Brushes.LightSkyBlue
            }
        };
        var description = $"{Display(connection.Source)}.{connection.Signal} -> {input.Name} payload" +
            (inherited ? " (inherited; read-only)" : "");
        ToolTip.SetTip(button, description);
        Avalonia.Automation.AutomationProperties.SetName(button, description);
        button.Click += (_, _) => OpenPayloadEditor(button, connection, input, inherited);
        var row = new Grid { Height = 28, ColumnDefinitions = new ColumnDefinitions("Auto,*") };
        row.Children.Add(button);
        var label = new TextBlock
        {
            Text = connection.Signal + " payload", Foreground = Brushes.LightGray, FontSize = 11,
            TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(4, 0)
        };
        ToolTip.SetTip(label, description);
        Grid.SetColumn(label, 1);
        row.Children.Add(label);
        return row;
    }

    private void OpenPayloadEditor(Control anchor, EventConnection connection, EventGraphInput input, bool inherited)
    {
        _payloadFlyout?.Hide();
        var root = _root;
        var editable = !root.ReadOnly && !inherited;
        var values = connection.PayloadValues?.ToDictionary(pair => pair.Key, pair => pair.Value.Clone(), StringComparer.Ordinal)
            ?? new Dictionary<string, JsonElement>(StringComparer.Ordinal);
        var fields = new StackPanel { Spacing = 8 };
        var error = new TextBlock { Foreground = Brushes.OrangeRed, TextWrapping = TextWrapping.Wrap };
        var apply = new Button { Name = "ApplyInputPayload", Content = "Apply", IsEnabled = editable };
        var cancel = new Button { Name = "CancelInputPayload", Content = "Cancel" };
        var resetFields = new List<Action<object>>();
        var nodes = new List<PropertyNode>();
        var failed = false;
        var content = new StackPanel { Width = 360, Spacing = 8 };
        content.Children.Add(new TextBlock { Text = input.Name + " payload", FontWeight = FontWeight.Bold });
        content.Children.Add(new TextBlock
        {
            Text = inherited ? "Inherited connection (read-only)." :
                "Configure the payload sent by this connection.",
            TextWrapping = TextWrapping.Wrap
        });
        content.Children.Add(new ScrollViewer { MaxHeight = 420, Content = fields });
        content.Children.Add(error);
        var reset = new Button { Name = "ResetInputPayload", Content = "Reset to defaults", IsEnabled = editable };
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { reset, cancel, apply } };
        content.Children.Add(actions);
        var flyout = new Flyout { Content = content, Placement = PlacementMode.Left };
        _payloadFlyout = flyout;
        FlyoutBase.SetAttachedFlyout(anchor, flyout);
        void Report(Exception exception)
        {
            failed = true;
            error.Text = exception.InnerException?.Message ?? exception.Message;
            _resources.Get<ILogModel>().Log($"Could not configure event input payload: {exception}");
            apply.IsEnabled = false;
        }
        void ValidateEditors()
        {
            if (failed) return;
            error.Text = string.Join(Environment.NewLine, nodes.Where(node => node.HasValidationError).Select(node => node.ValidationError));
            apply.IsEnabled = editable && !failed && nodes.All(node => !node.HasValidationError);
        }
        try
        {
            var properties = _resources.Get<IPropertyModel>();
            EventGraphPayload.Validate(input.EventType, values, properties);
            var defaults = Activator.CreateInstance(input.EventType);
            foreach (var group in EventGraphPayload.Properties(input.EventType).GroupBy(info => TypeOPropertyAttribute.Find(info).Group ?? "General"))
            {
                fields.Children.Add(new TextBlock { Text = group.Key, FontWeight = FontWeight.SemiBold });
                foreach (var info in group)
                {
                    var metadata = TypeOPropertyAttribute.Find(info);
                    var definition = properties.Get(info.PropertyType)
                        ?? throw new InvalidOperationException($"Register a property definition for payload property '{info.Name}' ({info.PropertyType.FullName}).");
                    var property = new Property
                    {
                        Name = info.Name, Description = metadata.Description, Group = metadata.Group,
                        DeclaringTypeName = info.DeclaringType.FullName, Type = info.PropertyType, ReadOnly = !editable,
                        Value = values.TryGetValue(info.Name, out var saved)
                            ? EventGraphPayload.ReadValue(info, saved, properties) : info.GetValue(defaults)
                    };
                    _hooks.Shoot(new EventGraphPayloadPropertyHook
                    {
                        Project = _project, Target = EventGraphModel.FindComponent(root, connection.Target),
                        EventType = input.EventType, Property = property
                    });
                    var template = properties.GetTemplate(property.PropertyTemplateType ?? definition.PropertyTemplateType);
                    if (template is PanelPropertyTemplate)
                        throw new NotSupportedException($"Payload property '{info.Name}' needs an inline property editor.");
                    void SaveValue()
                    {
                        var value = JsonSerializer.SerializeToElement(property.Value, property.Value?.GetType() ?? definition.ValueType, JSON.CreateOptions());
                        EventGraphPayload.ReadValue(info, value, properties);
                        values[info.Name] = value;
                    }
                    void ValueChanged(PropertyNode changed, object value)
                    {
                        try
                        {
                            property.Value = value;
                            SaveValue();
                            changed.ValidationError = null;
                        }
                        catch (Exception exception) when (exception is JsonException or InvalidOperationException or NotSupportedException or ArgumentException)
                        {
                            changed.ValidationError = exception.Message;
                        }
                        changed.RefreshValue();
                        ValidateEditors();
                    }
                    SaveValue();
                    var node = template?.CreateNode(null, property, ValueChanged) ?? definition.CreateNode(null, property, ValueChanged);
                    nodes.Add(node);
                    var editor = new ContentControl
                    {
                        Content = node, ContentTemplate = template?.CreateTemplate() ?? definition.CreateTemplate()
                            ?? throw new InvalidOperationException($"No editor template is registered for '{info.Name}'."),
                        HorizontalContentAlignment = HorizontalAlignment.Stretch, IsEnabled = editable
                    };
                    resetFields.Add(payload =>
                    {
                        property.Value = info.GetValue(payload);
                        SaveValue();
                        node.ValidationError = null;
                        node.RefreshValue();
                    });
                    var label = new TextBlock { Text = info.Name };
                    ToolTip.SetTip(label, metadata.Description);
                    fields.Children.Add(new StackPanel { Spacing = 2, Children = { label, editor } });
                }
            }
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException or NotSupportedException or ArgumentException or TargetInvocationException)
        {
            Report(exception);
        }
        cancel.Click += (_, _) => flyout.Hide();
        reset.Click += (_, _) =>
        {
            try
            {
                var defaults = Activator.CreateInstance(input.EventType);
                resetFields.ForEach(resetField => resetField(defaults));
                ValidateEditors();
            }
            catch (Exception exception) when (exception is JsonException or InvalidOperationException or NotSupportedException or ArgumentException or TargetInvocationException)
            {
                Report(exception);
            }
        };
        apply.Click += (_, _) =>
        {
            try
            {
                if (!editable || _disposed || root.ReadOnly || !ReferenceEquals(_root, root) ||
                    root.Template?.Code is not EventComponentCode || !root.EventGraph.Connections.Contains(connection))
                    throw new InvalidOperationException("The graph connection changed or is read-only. Reopen its payload editor.");
                EventGraphPayload.Validate(input.EventType, values, _resources.Get<IPropertyModel>());
                var previous = connection.PayloadValues;
                var changed = (previous?.Count ?? 0) != values.Count || values.Any(pair => previous == null ||
                    !previous.TryGetValue(pair.Key, out var value) || !JsonElement.DeepEquals(pair.Value, value));
                var index = root.EventGraph.Connections.IndexOf(connection);
                flyout.Hide();
                if (!changed) return;
                Change("Change event input payload", graph => graph.Connections[index].PayloadValues =
                    values.Count == 0 ? null : values.ToDictionary(pair => pair.Key, pair => pair.Value.Clone(), StringComparer.Ordinal));
            }
            catch (Exception exception) when (exception is InvalidOperationException or ArgumentException)
            {
                Report(exception);
            }
        };
        flyout.ShowAt(anchor);
    }
}
