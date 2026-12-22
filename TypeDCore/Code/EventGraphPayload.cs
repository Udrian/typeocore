using System.Reflection;
using System.Text.Json;
using TypeD.Helpers;
using TypeD.Models.Data;
using TypeD.Models.Interfaces;
using TypeOEngine.Typedeaf.Core.Attributes;
using TypeOEngine.Typedeaf.Core.Engine.Events;

namespace TypeDCore.Code;

internal static class EventGraphPayload
{
    internal static IReadOnlyList<PropertyInfo> Properties(Type type) => type == null
        ? Array.Empty<PropertyInfo>()
        : type.GetProperties(BindingFlags.Instance | BindingFlags.Public)
            .Where(property => property.GetMethod?.IsPublic == true && property.SetMethod?.IsPublic == true
                && property.GetIndexParameters().Length == 0 && TypeOPropertyAttribute.Find(property) != null
                && !property.SetMethod.ReturnParameter.GetRequiredCustomModifiers()
                    .Contains(typeof(System.Runtime.CompilerServices.IsExternalInit)))
            .OrderBy(property => property.Name, StringComparer.Ordinal).ToList();

    internal static bool CanConfigure(Type type) => type != null && typeof(TypeOEvent).IsAssignableFrom(type)
        && !type.IsAbstract && !type.ContainsGenericParameters && type.IsVisible
        && type.GetConstructor(Type.EmptyTypes) != null && Properties(type).Count != 0;

    internal static object ReadValue(PropertyInfo property, JsonElement value, IPropertyModel properties)
    {
        var type = properties?.Get(property.PropertyType)?.ValueType ?? property.PropertyType;
        if (type.IsAbstract && type.IsAssignableFrom(property.PropertyType)) type = property.PropertyType;
        try { return value.Deserialize(type, JSON.CreateOptions()); }
        catch (Exception exception) when (exception is JsonException or NotSupportedException or ArgumentException or InvalidOperationException)
        {
            throw new InvalidOperationException($"Invalid payload value for '{property.Name}': {exception.Message}", exception);
        }
    }

    internal static void Validate(Type type, Dictionary<string, JsonElement> values, IPropertyModel properties)
    {
        if (values?.Count is not > 0) return;
        if (!CanConfigure(type))
            throw new InvalidOperationException("This input does not expose a configurable event payload with a public parameterless constructor.");
        var available = Properties(type).ToDictionary(property => property.Name, StringComparer.Ordinal);
        foreach (var pair in values)
        {
            if (!available.TryGetValue(pair.Key, out var property))
                throw new InvalidOperationException($"Input payload property '{pair.Key}' is not an editable TypeOProperty.");
            if (properties?.Get(property.PropertyType) == null)
                throw new InvalidOperationException($"Register a property definition for payload property '{pair.Key}' ({property.PropertyType.FullName}).");
            ReadValue(property, pair.Value, properties);
        }
    }
}
