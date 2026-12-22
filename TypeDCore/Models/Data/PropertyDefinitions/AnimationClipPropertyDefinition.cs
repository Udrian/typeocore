using System.Text.Json;
using System.Text.Json.Serialization;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using TypeD.Models.Data;
using TypeD.ViewModel;
using TypeOEngine.Typedeaf.Core.Entities.Drawables;

namespace TypeDCore.Models.Data.PropertyDefinitions;

/// <summary>Persists animation data and generates runtime clips; editing belongs to the Timeline.</summary>
public sealed class AnimationClipPropertyDefinition : IPropertyDefinition
{
    /// <inheritdoc/>
    public Type Type => typeof(AnimationClip);
    /// <inheritdoc/>
    public Type ValueType => Type;
    /// <inheritdoc/>
    public Type PropertyTemplateType => Type;
    /// <inheritdoc/>
    public JsonConverter JsonConverter => null;
    /// <inheritdoc/>
    public string ToCode(object value)
    {
        var clip = (AnimationClip)value;
        clip.Validate();
        return $"global::TypeOEngine.Typedeaf.Core.Entities.Drawables.AnimationClip.FromJson({JsonSerializer.Serialize(clip.ToJson())})";
    }
    /// <inheritdoc/>
    public PropertyNode CreateNode(Component component, Property property, Action<PropertyNode, object> valueChanged) =>
        new(component, property, valueChanged);
    /// <inheritdoc/>
    public IDataTemplate CreateTemplate() => new FuncDataTemplate<PropertyNode>((_, _) =>
        new TextBlock { Text = "Edit layers and poses in the Timeline panel.", TextWrapping = Avalonia.Media.TextWrapping.Wrap });
}
