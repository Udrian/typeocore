using TypeD.Models.Data;
using TypeOEngine.Typedeaf.Core;

namespace TypeDCore.Components;

public static partial class CoreComponent
{
    /// <summary>Creates the base component for authored logic states.</summary>
    public static Component LogicStateComponent() => new()
    {
        ClassName = typeof(LogicStateDefinition).Name,
        Namespace = typeof(LogicStateDefinition).Namespace,
        Template = new LogicStateComponentTemplate(),
        Icon = "logic.png"
    };
}
